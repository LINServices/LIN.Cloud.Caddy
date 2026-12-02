using LIN.Cloud.Caddy.Persistence.Models;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Interfaces;
using LIN.Cloud.Caddy.Services.Models;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LIN.Cloud.Caddy.Services.Implementations;

internal class TelemetryService(IRequestLogRepository repository) : ITelemetryService
{
    private static readonly TimeSpan DefaultRange = TimeSpan.FromHours(24);
    private const int MaxBuckets = 2000;
    internal const int MaxHosts = 100;

    public async Task<IngestResult> Ingest(string payload)
    {
        var received = 0;
        var invalid = 0;
        var logs = new List<RequestLogEntity>();

        foreach (var raw in SplitEvents(payload))
        {
            received++;
            var log = Parse(raw);
            if (log is null)
                invalid++;
            else
                logs.Add(log);
        }

        var inserted = await repository.AddNewAsync(logs);
        return new IngestResult(received, inserted, invalid);
    }

    /// <summary>
    /// Admite NDJSON (una línea por evento, como lo escribe Caddy) o un arreglo JSON.
    /// </summary>
    private static IEnumerable<string> SplitEvents(string payload)
    {
        var trimmed = payload.AsSpan().TrimStart();
        if (trimmed.Length > 0 && trimmed[0] == '[')
        {
            List<string> items = [];
            try
            {
                using var doc = JsonDocument.Parse(payload);
                foreach (var element in doc.RootElement.EnumerateArray())
                    items.Add(element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : element.GetRawText());
            }
            catch (JsonException)
            {
                items = [payload];
            }
            return items;
        }

        return payload.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Convierte una entrada del access log de Caddy en entidad. Devuelve null si no es válida.
    /// </summary>
    internal static RequestLogEntity? Parse(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return null;

            if (!root.TryGetProperty("request", out var request) || request.ValueKind != JsonValueKind.Object)
                return null;

            var timestamp = ReadTimestamp(root);
            if (timestamp is null)
                return null;

            return new RequestLogEntity
            {
                // El texto del evento incluye ts, IP/puerto de origen y duración: es único por solicitud
                // y siempre igual al reenviarse, así que su hash sirve para deduplicar.
                Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.Trim()))),
                Timestamp = timestamp.Value,
                Host = Truncate(NormalizeHost(ReadString(request, "host")), 255),
                Method = Truncate(ReadString(request, "method"), 16),
                Uri = Truncate(ReadString(request, "uri"), 2048),
                RemoteIp = Truncate(ReadString(request, "client_ip") is { Length: > 0 } client ? client : ReadString(request, "remote_ip"), 64),
                Status = root.TryGetProperty("status", out var status) && status.TryGetInt32(out var s) ? s : 0,
                // Un valor no finito (p. ej. 1e400) haría fallar el insert en SQL Server y bloquearía el lote.
                DurationMs = root.TryGetProperty("duration", out var duration) && duration.TryGetDouble(out var d) && double.IsFinite(d * 1000) && d >= 0 ? d * 1000 : 0,
                Size = root.TryGetProperty("size", out var size) && size.TryGetInt64(out var z) ? z : 0
            };
        }
        catch (Exception)
        {
            // Cualquier dato inesperado invalida solo esta línea: nunca debe bloquear el lote completo
            // (un error aquí haría que el agente reintentara el mismo lote para siempre).
            return null;
        }
    }

    // Rango aceptado para ts: evita desbordes al convertir y fechas absurdas.
    private static readonly DateTime MinTimestamp = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MaxTimestamp = new(2200, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly double MinSeconds = (MinTimestamp - DateTime.UnixEpoch).TotalSeconds;
    private static readonly double MaxSeconds = (MaxTimestamp - DateTime.UnixEpoch).TotalSeconds;

    private static DateTime? ReadTimestamp(JsonElement root)
    {
        if (!root.TryGetProperty("ts", out var ts))
            return null;

        // Por defecto Caddy escribe ts como segundos Unix con decimales.
        if (ts.ValueKind == JsonValueKind.Number && ts.TryGetDouble(out var seconds))
            return seconds >= MinSeconds && seconds < MaxSeconds
                ? DateTime.UnixEpoch.AddTicks((long)(seconds * TimeSpan.TicksPerSecond))
                : null;

        if (ts.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed >= MinTimestamp && parsed < MaxTimestamp ? parsed : null;

        return null;
    }

    private static string ReadString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    /// <summary>
    /// Minúsculas y sin puerto ("App.com:443" → "app.com"; respeta IPv6 "[::1]:80" → "[::1]").
    /// </summary>
    internal static string NormalizeHost(string host)
    {
        host = host.Trim().ToLowerInvariant();
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']');
            return end > 0 ? host[..(end + 1)] : host;
        }

        var colon = host.LastIndexOf(':');
        return colon > 0 && host.IndexOf(':') == colon ? host[..colon] : host;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to)
    {
        var end = to is null ? DateTime.UtcNow : AsUtc(to.Value);
        var start = from is null ? end - DefaultRange : AsUtc(from.Value);
        return (start, end);
    }

    // Fechas sin zona horaria se interpretan como UTC.
    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => value
    };

    public async Task<List<HostTelemetrySummary>> GetSummary(DateTime? from, DateTime? to)
    {
        var (start, end) = Range(from, to);
        var result = await repository.GetSummaryAsync(start, end);
        return [.. result.OrderByDescending(r => r.Total)];
    }

    // SQL Server devuelve datetime2 sin zona (Kind=Unspecified); los datos se guardan en UTC.
    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>
    /// Normaliza, quita duplicados y separa por comas ("a.com,b.com" equivale a dos hosts).
    /// </summary>
    internal static List<string> NormalizeHosts(IEnumerable<string>? hosts)
    {
        return (hosts ?? [])
            .SelectMany(h => (h ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(h => Truncate(NormalizeHost(h), 255))
            .Where(h => h.Length > 0)
            .Distinct()
            .ToList();
    }

    private static string? ValidateHosts(List<string> hosts) => hosts.Count switch
    {
        0 => "Se requiere al menos un host.",
        > MaxHosts => $"Se admiten como máximo {MaxHosts} hosts por consulta.",
        _ => null
    };

    public async Task<(bool Success, string Message, HostTelemetrySummary? Data)> GetHostSummary(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var list = NormalizeHosts(hosts);
        if (ValidateHosts(list) is { } error)
            return (false, error, null);

        var (start, end) = Range(from, to);
        var summary = await repository.GetGroupSummaryAsync(list, start, end);
        if (summary.Total == 0)
            return (true, string.Empty, null);

        summary.Host = string.Join(",", list);
        return (true, string.Empty, summary);
    }

    public async Task<(bool Success, string Message, List<TelemetryBucket> Data)> GetTimeline(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? interval)
    {
        var list = NormalizeHosts(hosts);
        if (ValidateHosts(list) is { } error)
            return (false, error, []);

        var bucketMinutes = ParseInterval(interval);
        if (bucketMinutes is null)
            return (false, "Intervalo inválido. Use: 1m, 5m, 15m, 1h, 6h, 1d (o minute, hour, day).", []);

        var (start, end) = Range(from, to);
        if (end <= start)
            return (false, "'from' debe ser anterior a 'to'.", []);

        if ((end - start).TotalMinutes / bucketMinutes.Value > MaxBuckets)
            return (false, $"El rango produce más de {MaxBuckets} intervalos; use un intervalo mayor.", []);

        var data = await repository.GetTimelineAsync(list, start, end, bucketMinutes.Value);
        foreach (var bucket in data)
            bucket.Start = Utc(bucket.Start);

        return (true, string.Empty, data);
    }

    internal static int? ParseInterval(string? interval)
    {
        switch (interval?.Trim().ToLowerInvariant())
        {
            case null or "" or "hour": return 60;
            case "minute": return 1;
            case "day": return 1440;
        }

        var value = interval.Trim().ToLowerInvariant();
        var unit = value[^1];
        if (!int.TryParse(value[..^1], out var amount) || amount <= 0)
            return null;

        int? minutes = unit switch
        {
            'm' => amount,
            'h' => amount * 60,
            'd' => amount * 1440,
            _ => null
        };
        return minutes is > 0 and <= 43200 ? minutes : null;
    }

    public async Task<(bool Success, string Message, List<StatusCount> Data)> GetStatusCounts(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var list = NormalizeHosts(hosts);
        if (ValidateHosts(list) is { } error)
            return (false, error, []);

        var (start, end) = Range(from, to);
        return (true, string.Empty, await repository.GetStatusCountsAsync(list, start, end));
    }

    public async Task<int> PurgeOld(int retentionDays, CancellationToken cancellationToken = default)
    {
        return await repository.DeleteOlderThanAsync(DateTime.UtcNow.AddDays(-retentionDays), cancellationToken);
    }
}

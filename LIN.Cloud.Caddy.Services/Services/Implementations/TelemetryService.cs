using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIN.Cloud.Caddy.Persistence.Dtos;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

internal class TelemetryService(IRequestLogRepository repository, IGeoLocator geoLocator) : ITelemetryService
{
    internal const int MaxHosts = 100;
    private const int MaxBuckets = 2000;
    private const int DefaultTop = 100;
    private const int MaxTop = 500;
    private const int MaxSearchLength = 200;

    private static readonly TimeSpan DefaultRange = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxRouteRange = TimeSpan.FromDays(31);

    // Rango aceptado para ts: evita desbordes al convertir y fechas absurdas.
    private static readonly DateTime MinTimestamp = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MaxTimestamp = new(2200, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly double MinSeconds = (MinTimestamp - DateTime.UnixEpoch).TotalSeconds;
    private static readonly double MaxSeconds = (MaxTimestamp - DateTime.UnixEpoch).TotalSeconds;

    public async Task<IngestResult> Ingest(string payload)
    {
        var parsed = SplitEvents(payload).Select(Parse).ToList();
        var logs = parsed.OfType<RequestLogEntity>().ToList();
        Locate(logs);

        var inserted = await repository.AddNewAsync(logs);
        return new IngestResult(parsed.Count, inserted, parsed.Count - logs.Count);
    }

    public async Task<List<HostTelemetrySummary>> GetSummary(DateTime? from, DateTime? to)
    {
        var (start, end) = Range(from, to);
        var summaries = await repository.GetSummaryAsync(start, end);
        return [.. summaries.OrderByDescending(s => s.Total)];
    }

    public async Task<(bool Success, string Message, HostTelemetrySummary? Data)> GetHostSummary(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var normalizedHosts = NormalizeHosts(hosts);
        if (ValidateHosts(normalizedHosts) is { } error)
            return (false, error, null);

        var (start, end) = Range(from, to);
        var summary = await repository.GetGroupSummaryAsync(normalizedHosts, start, end);
        if (summary.Total == 0)
            return (true, string.Empty, null);

        summary.Host = string.Join(",", normalizedHosts);
        return (true, string.Empty, summary);
    }

    public async Task<(bool Success, string Message, List<TelemetryBucket> Data)> GetTimeline(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? interval)
    {
        var normalizedHosts = NormalizeHosts(hosts);
        if (ValidateHosts(normalizedHosts) is { } error)
            return (false, error, []);

        var bucketMinutes = ParseInterval(interval);
        if (bucketMinutes is null)
            return (false, "Intervalo inválido. Use: 1m, 5m, 15m, 1h, 6h, 1d (o minute, hour, day).", []);

        var (start, end) = Range(from, to);
        if (end <= start)
            return (false, "'from' debe ser anterior a 'to'.", []);

        if ((end - start).TotalMinutes / bucketMinutes.Value > MaxBuckets)
            return (false, $"El rango produce más de {MaxBuckets} intervalos; use un intervalo mayor.", []);

        var buckets = await repository.GetTimelineAsync(normalizedHosts, start, end, bucketMinutes.Value);
        foreach (var bucket in buckets)
            bucket.Start = Utc(bucket.Start);

        return (true, string.Empty, buckets);
    }

    public async Task<(bool Success, string Message, List<StatusCount> Data)> GetStatusCounts(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var normalizedHosts = NormalizeHosts(hosts);
        if (ValidateHosts(normalizedHosts) is { } error)
            return (false, error, []);

        var (start, end) = Range(from, to);
        return (true, string.Empty, await repository.GetStatusCountsAsync(normalizedHosts, start, end));
    }

    public async Task<(bool Success, string Message, List<RouteTelemetry> Data)> GetRoutes(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? search, int? top)
    {
        var normalizedHosts = NormalizeHosts(hosts);
        if (ValidateHosts(normalizedHosts) is { } error)
            return (false, error, []);

        // Un 'to' cercano a DateTime.MinValue haría desbordar la resta del rango por defecto.
        if (to is not null && AsUtc(to.Value) < DateTime.MinValue + DefaultRange)
            return (false, "'from' debe ser anterior a 'to'.", []);

        var (start, end) = Range(from, to);
        if (end <= start)
            return (false, "'from' debe ser anterior a 'to'.", []);

        if (end - start > MaxRouteRange)
            return (false, "El rango no puede superar 31 días.", []);

        var limit = top ?? DefaultTop;
        if (limit is < 1 or > MaxTop)
            return (false, "'top' debe estar entre 1 y 500.", []);

        var filter = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (filter?.Length > MaxSearchLength)
            return (false, "'search' admite como máximo 200 caracteres.", []);

        return (true, string.Empty, await repository.GetRoutesAsync(normalizedHosts, start, end, filter, limit));
    }

    public async Task<(bool Success, string Message, List<CountryTelemetry> Data)> GetCountries(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var normalizedHosts = NormalizeHosts(hosts);
        if (ValidateHosts(normalizedHosts) is { } error)
            return (false, error, []);

        // Un 'to' cercano a DateTime.MinValue haría desbordar la resta del rango por defecto.
        if (to is not null && AsUtc(to.Value) < DateTime.MinValue + DefaultRange)
            return (false, "'from' debe ser anterior a 'to'.", []);

        var (start, end) = Range(from, to);
        if (end <= start)
            return (false, "'from' debe ser anterior a 'to'.", []);

        if (end - start > MaxRouteRange)
            return (false, "El rango no puede superar 31 días.", []);

        return (true, string.Empty, await repository.GetCountriesAsync(normalizedHosts, start, end));
    }

    public async Task<int> BackfillPaths(int batchSize, CancellationToken cancellationToken = default)
    {
        var pending = await repository.GetWithoutPathAsync(batchSize, cancellationToken);
        if (pending.Count == 0)
            return 0;

        var updated = 0;
        foreach (var route in pending.GroupBy(r => RoutePath.Normalize(r.Uri)))
            updated += await repository.SetPathAsync(route.Key, [.. route.Select(r => r.Id)], cancellationToken);

        // Si no se actualizó nada, devolver 0 evita que el llamador repita el mismo lote para siempre.
        return updated > 0 ? pending.Count : 0;
    }

    public async Task<int> PurgeOld(int retentionDays, CancellationToken cancellationToken = default)
    {
        return await repository.DeleteOlderThanAsync(DateTime.UtcNow.AddDays(-retentionDays), cancellationToken);
    }

    // Convierte una entrada del access log de Caddy en entidad. Devuelve null si no es válida.
    internal static RequestLogEntity? Parse(string raw)
    {
        try
        {
            return ParseEntry(raw);
        }
        catch (Exception)
        {
            // Cualquier dato inesperado invalida solo esta línea: nunca debe bloquear el lote completo
            // (un error aquí haría que el agente reintentara el mismo lote para siempre).
            return null;
        }
    }

    // Minúsculas y sin puerto ("App.com:443" → "app.com"; respeta IPv6 "[::1]:80" → "[::1]").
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

    // Normaliza, quita duplicados y separa por comas ("a.com,b.com" equivale a dos hosts).
    internal static List<string> NormalizeHosts(IEnumerable<string>? hosts)
    {
        return (hosts ?? [])
            .SelectMany(h => (h ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(h => Truncate(NormalizeHost(h), 255))
            .Where(h => h.Length > 0)
            .Distinct()
            .ToList();
    }

    internal static int? ParseInterval(string? interval)
    {
        var value = interval?.Trim().ToLowerInvariant();
        if (value is null or "" or "hour")
            return 60;

        if (value is "minute")
            return 1;

        if (value is "day")
            return 1440;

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

    // Asigna país, región y ciudad según RemoteIp. Cada IP distinta del lote se resuelve una sola vez.
    // Sin base GeoIP (Locate devuelve null) las tres columnas quedan en null para que el relleno las procese después.
    private void Locate(List<RequestLogEntity> logs)
    {
        var cache = new Dictionary<string, GeoLocation?>(StringComparer.Ordinal);
        foreach (var log in logs)
        {
            if (!cache.TryGetValue(log.RemoteIp, out var geo))
            {
                geo = geoLocator.Locate(log.RemoteIp);
                cache[log.RemoteIp] = geo;
            }

            log.Country = geo?.Country;
            log.Region = geo?.Region;
            log.City = geo?.City;
        }
    }

    // Admite NDJSON (una línea por evento, como lo escribe Caddy) o un arreglo JSON.
    private static IEnumerable<string> SplitEvents(string payload)
    {
        var trimmed = payload.AsSpan().TrimStart();
        if (trimmed.Length > 0 && trimmed[0] == '[')
            return SplitJsonArray(payload);

        return payload.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static List<string> SplitJsonArray(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.EnumerateArray()
                .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.GetRawText())
                .ToList();
        }
        catch (JsonException)
        {
            return [payload];
        }
    }

    private static RequestLogEntity? ParseEntry(string raw)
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
            Path = RoutePath.Normalize(ReadString(request, "uri")),
            RemoteIp = Truncate(ReadString(request, "client_ip") is { Length: > 0 } client ? client : ReadString(request, "remote_ip"), 64),
            Status = root.TryGetProperty("status", out var status) && status.TryGetInt32(out var s) ? s : 0,
            // Un valor no finito (p. ej. 1e400) haría fallar el insert en SQL Server y bloquearía el lote.
            DurationMs = root.TryGetProperty("duration", out var duration) && duration.TryGetDouble(out var d) && double.IsFinite(d * 1000) && d >= 0 ? d * 1000 : 0,
            Size = root.TryGetProperty("size", out var size) && size.TryGetInt64(out var z) ? z : 0
        };
    }

    private static DateTime? ReadTimestamp(JsonElement root)
    {
        if (!root.TryGetProperty("ts", out var ts))
            return null;

        // Por defecto Caddy escribe ts como segundos Unix con decimales.
        if (ts.ValueKind == JsonValueKind.Number && ts.TryGetDouble(out var seconds))
            return seconds >= MinSeconds && seconds < MaxSeconds ? DateTime.UnixEpoch.AddTicks((long)(seconds * TimeSpan.TicksPerSecond)) : null;

        if (ts.ValueKind == JsonValueKind.String && DateTime.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed >= MinTimestamp && parsed < MaxTimestamp ? parsed : null;

        return null;
    }

    private static string ReadString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string Truncate(string value, int max)
    {
        return value.Length <= max ? value : value[..max];
    }

    private static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to)
    {
        var end = to is null ? DateTime.UtcNow : AsUtc(to.Value);
        var start = from is null ? end - DefaultRange : AsUtc(from.Value);
        return (start, end);
    }

    // Fechas sin zona horaria se interpretan como UTC.
    private static DateTime AsUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => value
        };
    }

    // SQL Server devuelve datetime2 sin zona (Kind=Unspecified); los datos se guardan en UTC.
    private static DateTime Utc(DateTime value)
    {
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    private static string? ValidateHosts(List<string> hosts)
    {
        return hosts.Count switch
        {
            0 => "Se requiere al menos un host.",
            > MaxHosts => $"Se admiten como máximo {MaxHosts} hosts por consulta.",
            _ => null
        };
    }
}

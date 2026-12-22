using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIN.Cloud.Caddy.Models.Dtos.Telemetry;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Results;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Extensions;

namespace LIN.Cloud.Caddy.Services.Services.Telemetry.Implementations;

internal class TelemetryService(IRequestLogRepository repository, IGeoLocator geoLocator) : ITelemetryService
{
    private const int MaxHosts = 100;
    private const int MaxBuckets = 2000;
    private const int DefaultTop = 100;
    private const int MaxTop = 500;
    private const int MaxSearchLength = 200;
    private const int MaxHostLength = 255;
    private const string InvalidRangeError = "'from' must be earlier than 'to'.";

    private static readonly TimeSpan DefaultRange = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(31);

    // Rango aceptado para ts: evita desbordes al convertir y fechas absurdas.
    private static readonly DateTime MinTimestamp = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MaxTimestamp = new(2200, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly double MinSeconds = (MinTimestamp - DateTime.UnixEpoch).TotalSeconds;
    private static readonly double MaxSeconds = (MaxTimestamp - DateTime.UnixEpoch).TotalSeconds;

    public async Task<IngestResult> IngestAsync(string payload)
    {
        var parsed = SplitEvents(payload).Select(Parse).ToList();
        var logs = parsed.OfType<RequestLogEntity>().ToList();
        SetLocations(logs);

        var inserted = await repository.AddNewAsync(logs);
        return new IngestResult(parsed.Count, inserted, parsed.Count - logs.Count);
    }

    public async Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime? from, DateTime? to)
    {
        var (start, end) = Range(from, to);
        var summaries = await repository.GetSummaryAsync(start, end);
        return [.. summaries.OrderByDescending(s => s.Total)];
    }

    public async Task<Result<HostTelemetrySummary?>> GetHostSummaryAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var validHosts = ReadHosts(hosts);
        if (!validHosts.IsSuccess)
            return Result<HostTelemetrySummary?>.Failure(validHosts.Error);

        var (start, end) = Range(from, to);
        var summary = await repository.GetGroupSummaryAsync(validHosts.Value!, start, end);
        if (summary.Total == 0)
            return Result<HostTelemetrySummary?>.Success(null);

        return Result<HostTelemetrySummary?>.Success(summary with { Host = string.Join(',', validHosts.Value!) });
    }

    public async Task<Result<List<TelemetryBucket>>> GetTimelineAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? interval)
    {
        var validHosts = ReadHosts(hosts);
        if (!validHosts.IsSuccess)
            return Result<List<TelemetryBucket>>.Failure(validHosts.Error);

        if (ParseInterval(interval) is not { } bucketMinutes)
            return Result<List<TelemetryBucket>>.Failure("Invalid interval. Use: 1m, 5m, 15m, 1h, 6h, 1d (or minute, hour, day).");

        var (start, end) = Range(from, to);
        if (end <= start)
            return Result<List<TelemetryBucket>>.Failure(InvalidRangeError);

        if ((end - start).TotalMinutes / bucketMinutes > MaxBuckets)
            return Result<List<TelemetryBucket>>.Failure($"The range produces more than {MaxBuckets} intervals; use a larger interval.");

        var buckets = await repository.GetTimelineAsync(validHosts.Value!, start, end, bucketMinutes);

        // SQL Server devuelve datetime2 sin zona (Kind=Unspecified); los datos se guardan en UTC.
        return Result<List<TelemetryBucket>>.Success([.. buckets.Select(b => b with { Start = AsUtc(b.Start) })]);
    }

    public async Task<Result<List<StatusCount>>> GetStatusCountsAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var validHosts = ReadHosts(hosts);
        if (!validHosts.IsSuccess)
            return Result<List<StatusCount>>.Failure(validHosts.Error);

        var (start, end) = Range(from, to);
        return Result<List<StatusCount>>.Success(await repository.GetStatusCountsAsync(validHosts.Value!, start, end));
    }

    public async Task<Result<List<RouteTelemetry>>> GetRoutesAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? search, int? top)
    {
        var validHosts = ReadHosts(hosts);
        if (!validHosts.IsSuccess)
            return Result<List<RouteTelemetry>>.Failure(validHosts.Error);

        var range = LimitedRange(from, to);
        if (!range.IsSuccess)
            return Result<List<RouteTelemetry>>.Failure(range.Error);

        var limit = top ?? DefaultTop;
        if (limit is < 1 or > MaxTop)
            return Result<List<RouteTelemetry>>.Failure($"'top' must be between 1 and {MaxTop}.");

        var filter = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (filter?.Length > MaxSearchLength)
            return Result<List<RouteTelemetry>>.Failure($"'search' allows at most {MaxSearchLength} characters.");

        var (start, end) = range.Value;
        return Result<List<RouteTelemetry>>.Success(await repository.GetRoutesAsync(validHosts.Value!, start, end, filter, limit));
    }

    public async Task<Result<List<CountryTelemetry>>> GetCountriesAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to)
    {
        var validHosts = ReadHosts(hosts);
        if (!validHosts.IsSuccess)
            return Result<List<CountryTelemetry>>.Failure(validHosts.Error);

        var range = LimitedRange(from, to);
        if (!range.IsSuccess)
            return Result<List<CountryTelemetry>>.Failure(range.Error);

        var (start, end) = range.Value;
        return Result<List<CountryTelemetry>>.Success(await repository.GetCountriesAsync(validHosts.Value!, start, end));
    }

    public async Task<int> BackfillPathsAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var pending = await repository.GetWithoutPathAsync(batchSize, cancellationToken);
        if (pending.Count == 0)
            return 0;

        var updated = 0;
        foreach (var route in pending.GroupBy(r => r.Uri.ToRoutePath()))
            updated += await repository.SetPathAsync(route.Key, [.. route.Select(r => r.Id)], cancellationToken);

        // Si no se actualizó nada, devolver 0 evita que el llamador repita el mismo lote para siempre.
        return updated > 0 ? pending.Count : 0;
    }

    public async Task<int> BackfillLocationsAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var pending = await repository.GetWithoutCountryAsync(batchSize, cancellationToken);
        if (pending.Count == 0)
            return 0;

        var locations = LocateDistinct(pending.Select(r => r.RemoteIp));

        // Con la base disponible null no debería ocurrir; si ocurre se marca ZZ para no repetir la fila sin fin.
        var located = pending
            .Select(r => ToRequestLogGeo(r.Id, locations[r.RemoteIp] ?? GeoLocation.Unknown))
            .ToList();

        // Si no se actualizó nada, devolver 0 evita que el llamador repita el mismo lote para siempre.
        return await repository.SetGeoAsync(located, cancellationToken);
    }

    public async Task<int> PurgeOldAsync(int retentionDays, CancellationToken cancellationToken = default)
    {
        return await repository.DeleteOlderThanAsync(DateTime.UtcNow.AddDays(-retentionDays), cancellationToken);
    }

    // Sin base GeoIP (Locate devuelve null) las tres columnas quedan en null para que el relleno las procese después.
    private void SetLocations(List<RequestLogEntity> logs)
    {
        var locations = LocateDistinct(logs.Select(l => l.RemoteIp));
        foreach (var log in logs)
        {
            var location = locations[log.RemoteIp];
            log.Country = location?.Country;
            log.Region = location?.Region;
            log.City = location?.City;
        }
    }

    // Cada IP distinta del lote se resuelve una sola vez.
    private Dictionary<string, GeoLocation?> LocateDistinct(IEnumerable<string> ips)
    {
        return ips.Distinct().ToDictionary(i => i, i => geoLocator.Locate(i));
    }

    // Convierte una entrada del access log de Caddy en entidad. Devuelve null si no es válida.
    internal static RequestLogEntity? Parse(string raw)
    {
        try
        {
            return ParseEntry(raw);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
        {
            // Un dato inesperado invalida solo esta línea: nunca debe bloquear el lote completo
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
            .Select(h => Truncate(NormalizeHost(h), MaxHostLength))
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

        var uri = ReadString(request, "uri");
        var clientIp = ReadString(request, "client_ip");

        return new RequestLogEntity
        {
            Id = HashEvent(raw),
            Timestamp = timestamp.Value,
            Host = Truncate(NormalizeHost(ReadString(request, "host")), MaxHostLength),
            Method = Truncate(ReadString(request, "method"), 16),
            Uri = Truncate(uri, 2048),
            Path = uri.ToRoutePath(),
            RemoteIp = Truncate(clientIp.Length > 0 ? clientIp : ReadString(request, "remote_ip"), 64),
            Status = root.TryGetProperty("status", out var status) && status.TryGetInt32(out var code) ? code : 0,
            DurationMs = ReadDurationMs(root),
            Size = root.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0
        };
    }

    // El texto del evento incluye ts, IP/puerto de origen y duración: es único por solicitud
    // y siempre igual al reenviarse, así que su hash sirve para deduplicar.
    private static string HashEvent(string raw)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.Trim())));
    }

    private static double ReadDurationMs(JsonElement root)
    {
        if (!root.TryGetProperty("duration", out var duration) || !duration.TryGetDouble(out var seconds))
            return 0;

        // Un valor no finito (p. ej. 1e400) haría fallar el insert en SQL Server y bloquearía el lote.
        var milliseconds = seconds * 1000;
        return double.IsFinite(milliseconds) && milliseconds >= 0 ? milliseconds : 0;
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

    private static (DateTime Start, DateTime End) Range(DateTime? from, DateTime? to)
    {
        var end = to is null ? DateTime.UtcNow : AsUtc(to.Value);
        var start = from is null ? end - DefaultRange : AsUtc(from.Value);
        return (start, end);
    }

    private static Result<(DateTime Start, DateTime End)> LimitedRange(DateTime? from, DateTime? to)
    {
        // Un 'to' cercano a DateTime.MinValue haría desbordar la resta del rango por defecto.
        if (to is not null && AsUtc(to.Value) < DateTime.MinValue + DefaultRange)
            return Result<(DateTime Start, DateTime End)>.Failure(InvalidRangeError);

        var (start, end) = Range(from, to);
        if (end <= start)
            return Result<(DateTime Start, DateTime End)>.Failure(InvalidRangeError);

        if (end - start > MaxRange)
            return Result<(DateTime Start, DateTime End)>.Failure($"The range cannot exceed {MaxRange.Days} days.");

        return Result<(DateTime Start, DateTime End)>.Success((start, end));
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

    private static Result<List<string>> ReadHosts(IEnumerable<string> hosts)
    {
        var normalizedHosts = NormalizeHosts(hosts);
        return normalizedHosts.Count switch
        {
            0 => Result<List<string>>.Failure("At least one host is required."),
            > MaxHosts => Result<List<string>>.Failure($"At most {MaxHosts} hosts are allowed per query."),
            _ => Result<List<string>>.Success(normalizedHosts)
        };
    }

    private static RequestLogGeo ToRequestLogGeo(string id, GeoLocation location)
    {
        return new RequestLogGeo { Id = id, Country = location.Country, Region = location.Region, City = location.City };
    }
}

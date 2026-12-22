using System.Runtime.CompilerServices;
using LIN.Cloud.Caddy.Models.Dtos.Telemetry;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Persistence.Repositories.Implementations;

internal class RequestLogRepository(AppDbContext context) : IRequestLogRepository
{
    // SQL Server admite ~2100 parámetros por consulta.
    private const int LookupChunkSize = 1000;

    // Borrado por lotes: transacciones cortas que no superan el timeout, por debajo del umbral de
    // escalado de bloqueos de SQL Server (5000 por objeto), así la ingesta sigue funcionando.
    private const int DeleteBatchSize = 4000;

    private const string Counts = """
        COUNT_BIG(*) AS Total,
        ISNULL(SUM(CASE WHEN Status BETWEEN 200 AND 299 THEN CAST(1 AS bigint) ELSE 0 END), 0) AS Status2xx,
        ISNULL(SUM(CASE WHEN Status BETWEEN 300 AND 399 THEN CAST(1 AS bigint) ELSE 0 END), 0) AS Status3xx,
        ISNULL(SUM(CASE WHEN Status BETWEEN 400 AND 499 THEN CAST(1 AS bigint) ELSE 0 END), 0) AS Status4xx,
        ISNULL(SUM(CASE WHEN Status >= 500 THEN CAST(1 AS bigint) ELSE 0 END), 0) AS Status5xx,
        ISNULL(AVG(DurationMs), 0) AS AvgDurationMs,
        ISNULL(MAX(DurationMs), 0) AS MaxDurationMs
        """;

    public async Task<int> AddNewAsync(IReadOnlyCollection<RequestLogEntity> logs)
    {
        // Descarta duplicados dentro del mismo lote.
        var uniqueLogs = logs.DistinctBy(l => l.Id).ToList();
        if (uniqueLogs.Count == 0)
            return 0;

        try
        {
            return await InsertMissingAsync(uniqueLogs);
        }
        catch (DbUpdateException)
        {
            // Un reintento cubre la carrera con otro lote concurrente que insertó los mismos eventos.
            context.ChangeTracker.Clear();
            return await InsertMissingAsync(uniqueLogs);
        }
    }

    public async Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime from, DateTime to)
    {
        return await context.Database.SqlQuery<HostTelemetrySummary>(FormattableStringFactory.Create(
            $$"""
            SELECT Host, {{Counts}}, ISNULL(SUM(Size), 0) AS TotalBytes
            FROM RequestLogs
            WHERE Timestamp >= {0} AND Timestamp < {1}
            GROUP BY Host
            """, [from, to]))
            .ToListAsync();
    }

    public async Task<HostTelemetrySummary> GetGroupSummaryAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to)
    {
        // Sin GROUP BY: siempre devuelve una fila (Total = 0 si no hay solicitudes).
        var summaries = await context.Database.SqlQuery<HostTelemetrySummary>(FormattableStringFactory.Create(
            $$"""
            SELECT CAST(N'' AS nvarchar(255)) AS Host, {{Counts}}, ISNULL(SUM(Size), 0) AS TotalBytes
            FROM RequestLogs
            WHERE Host IN ({{HostParams(hosts, 2)}}) AND Timestamp >= {0} AND Timestamp < {1}
            """, [from, to, .. hosts]))
            .ToListAsync();

        return summaries.Single();
    }

    public async Task<List<TelemetryBucket>> GetTimelineAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to, int bucketMinutes)
    {
        return await context.Database.SqlQuery<TelemetryBucket>(FormattableStringFactory.Create(
            $$"""
            SELECT b.Start, {{Counts}}
            FROM RequestLogs r
            CROSS APPLY (SELECT CAST(DATEADD(MINUTE, (DATEDIFF(MINUTE, 0, r.Timestamp) / {2}) * {2}, 0) AS datetime2) AS Start) b
            WHERE r.Host IN ({{HostParams(hosts, 3)}}) AND r.Timestamp >= {0} AND r.Timestamp < {1}
            GROUP BY b.Start
            """, [from, to, bucketMinutes, .. hosts]))
            .OrderBy(b => b.Start)
            .ToListAsync();
    }

    public async Task<List<StatusCount>> GetStatusCountsAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to)
    {
        return await context.Database.SqlQuery<StatusCount>(FormattableStringFactory.Create(
            $$"""
            SELECT Status, COUNT_BIG(*) AS Total, AVG(DurationMs) AS AvgDurationMs
            FROM RequestLogs
            WHERE Host IN ({{HostParams(hosts, 2)}}) AND Timestamp >= {0} AND Timestamp < {1}
            GROUP BY Status
            """, [from, to, .. hosts]))
            .OrderBy(s => s.Status)
            .ToListAsync();
    }

    public async Task<List<RouteTelemetry>> GetRoutesAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to, string? search, int top)
    {
        object[] args = search is null ? [from, to, top] : [from, to, top, $"%{Escape(search)}%"];
        var searchFilter = search is null ? string.Empty : "AND Path LIKE {3} ESCAPE N'\\'";

        return await context.Database.SqlQuery<RouteTelemetry>(FormattableStringFactory.Create(
            $$"""
            SELECT TOP ({2}) Method, Path,
                COUNT_BIG(*) AS Total,
                ISNULL(SUM(CASE WHEN Status BETWEEN 400 AND 499 THEN CAST(1 AS bigint) ELSE 0 END), 0) AS Status4xx,
                ISNULL(SUM(CASE WHEN Status >= 500 THEN CAST(1 AS bigint) ELSE 0 END), 0) AS Status5xx,
                ISNULL(AVG(DurationMs), 0) AS AvgDurationMs,
                ISNULL(APPROX_PERCENTILE_CONT(0.95) WITHIN GROUP (ORDER BY DurationMs), 0) AS P95DurationMs,
                ISNULL(MAX(DurationMs), 0) AS MaxDurationMs
            FROM RequestLogs
            WHERE Host IN ({{HostParams(hosts, args.Length)}}) AND Timestamp >= {0} AND Timestamp < {1} AND Path IS NOT NULL
                {{searchFilter}}
            GROUP BY Method, Path
            ORDER BY Total DESC, Path, Method
            """, [.. args, .. hosts]))
            .ToListAsync();
    }

    public async Task<List<RequestLogUri>> GetWithoutPathAsync(int take, CancellationToken cancellationToken = default)
    {
        return await context.Database
            .SqlQuery<RequestLogUri>($"SELECT TOP ({take}) Id, Uri FROM RequestLogs WHERE Path IS NULL")
            .ToListAsync(cancellationToken);
    }

    public async Task<int> SetPathAsync(string path, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
    {
        var updated = 0;
        foreach (var chunk in ids.Chunk(LookupChunkSize))
        {
            updated += await context.RequestLogs
                .Where(l => chunk.Contains(l.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.Path, path), cancellationToken);
        }

        return updated;
    }

    public async Task<List<CountryTelemetry>> GetCountriesAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to)
    {
        // Incluye los grupos "ZZ" (sin ubicación) y NULL (pendientes); Edge decide cómo mostrarlos.
        return await context.Database.SqlQuery<CountryTelemetry>(FormattableStringFactory.Create(
            $$"""
            SELECT Country, COUNT_BIG(*) AS Total
            FROM RequestLogs
            WHERE Host IN ({{HostParams(hosts, 2)}}) AND Timestamp >= {0} AND Timestamp < {1}
            GROUP BY Country
            ORDER BY Total DESC, Country
            """, [from, to, .. hosts]))
            .ToListAsync();
    }

    public async Task<List<RequestLogIp>> GetWithoutCountryAsync(int take, CancellationToken cancellationToken = default)
    {
        // Las más recientes primero: son las que se consultan antes (últimas 24 h).
        return await context.Database
            .SqlQuery<RequestLogIp>($"SELECT TOP ({take}) Id, RemoteIp FROM RequestLogs WHERE Country IS NULL ORDER BY Timestamp DESC")
            .ToListAsync(cancellationToken);
    }

    public async Task<int> SetGeoAsync(IReadOnlyCollection<RequestLogGeo> locations, CancellationToken cancellationToken = default)
    {
        var batches = locations
            .GroupBy(l => new GeoLocation(l.Country, l.Region, l.City), l => l.Id)
            .SelectMany(g => g.Chunk(LookupChunkSize), (g, i) => (Location: g.Key, Ids: i));

        var updated = 0;
        foreach (var (location, ids) in batches)
            updated += await SetLocationAsync(location, ids, cancellationToken);

        return updated;
    }

    public async Task<int> DeleteOlderThanAsync(DateTime before, CancellationToken cancellationToken = default)
    {
        var total = 0;
        int deleted;

        do
        {
            deleted = await context.Database.ExecuteSqlAsync($"DELETE TOP ({DeleteBatchSize}) FROM RequestLogs WHERE Timestamp < {before}", cancellationToken);
            total += deleted;
        }
        while (deleted >= DeleteBatchSize);

        return total;
    }

    private async Task<int> InsertMissingAsync(List<RequestLogEntity> logs)
    {
        var existingIds = await GetExistingIdsAsync(logs.Select(l => l.Id));

        var missingLogs = logs.Where(l => !existingIds.Contains(l.Id)).ToList();
        if (missingLogs.Count == 0)
            return 0;

        await context.RequestLogs.AddRangeAsync(missingLogs);
        await context.SaveChangesAsync();
        return missingLogs.Count;
    }

    // Solo filas aún sin procesar: no pisa lo que la ingesta concurrente ya resolvió.
    private async Task<int> SetLocationAsync(GeoLocation location, string[] ids, CancellationToken cancellationToken)
    {
        var (country, region, city) = location;

        return await context.RequestLogs
            .Where(l => ids.Contains(l.Id) && l.Country == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Country, country)
                .SetProperty(l => l.Region, region)
                .SetProperty(l => l.City, city), cancellationToken);
    }

    private async Task<HashSet<string>> GetExistingIdsAsync(IEnumerable<string> ids)
    {
        HashSet<string> existingIds = [];
        foreach (var chunk in ids.Chunk(LookupChunkSize))
        {
            var chunkIds = await context.RequestLogs
                .Where(l => chunk.Contains(l.Id))
                .Select(l => l.Id)
                .ToListAsync();

            existingIds.UnionWith(chunkIds);
        }

        return existingIds;
    }

    // Genera "{first}, {first+1}, ..." para un IN parametrizado (cada host viaja como parámetro, nunca como texto SQL).
    private static string HostParams(IReadOnlyCollection<string> hosts, int first)
    {
        if (hosts.Count == 0)
            throw new ArgumentException("At least one host is required.", nameof(hosts));

        return string.Join(", ", Enumerable.Range(first, hosts.Count).Select(i => $"{{{i}}}"));
    }

    // Comodines de LIKE como texto literal (con ESCAPE N'\').
    private static string Escape(string search)
    {
        return search
            .Replace(@"\", @"\\")
            .Replace("%", @"\%")
            .Replace("_", @"\_")
            .Replace("[", @"\[");
    }
}

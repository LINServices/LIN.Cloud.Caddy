using System.Runtime.CompilerServices;
using LIN.Cloud.Caddy.Persistence.Context;
using LIN.Cloud.Caddy.Persistence.Dtos;
using LIN.Cloud.Caddy.Persistence.Entities;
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
        var unique = logs.GroupBy(l => l.Id).Select(g => g.First()).ToList();
        if (unique.Count == 0)
            return 0;

        // Un reintento cubre la carrera con otro lote concurrente que insertó los mismos eventos.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var existing = await GetExistingIdsAsync(unique.Select(l => l.Id));

                var toInsert = unique.Where(l => !existing.Contains(l.Id)).ToList();
                if (toInsert.Count == 0)
                    return 0;

                await context.RequestLogs.AddRangeAsync(toInsert);
                await context.SaveChangesAsync();
                return toInsert.Count;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                context.ChangeTracker.Clear();
            }
        }
    }

    public async Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime from, DateTime to)
    {
        return await context.Database.SqlQuery<HostTelemetrySummary>(Sql(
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
        var summaries = await context.Database.SqlQuery<HostTelemetrySummary>(Sql(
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
        return await context.Database.SqlQuery<TelemetryBucket>(Sql(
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
        return await context.Database.SqlQuery<StatusCount>(Sql(
            $$"""
            SELECT Status, COUNT_BIG(*) AS Total, AVG(DurationMs) AS AvgDurationMs
            FROM RequestLogs
            WHERE Host IN ({{HostParams(hosts, 2)}}) AND Timestamp >= {0} AND Timestamp < {1}
            GROUP BY Status
            """, [from, to, .. hosts]))
            .OrderBy(s => s.Status)
            .ToListAsync();
    }

    public async Task<int> DeleteOlderThanAsync(DateTime before, CancellationToken cancellationToken = default)
    {
        var total = 0;
        while (true)
        {
            var deleted = await context.Database.ExecuteSqlAsync($"DELETE TOP ({DeleteBatchSize}) FROM RequestLogs WHERE Timestamp < {before}", cancellationToken);

            total += deleted;
            if (deleted < DeleteBatchSize)
                return total;
        }
    }

    private async Task<HashSet<string>> GetExistingIdsAsync(IEnumerable<string> ids)
    {
        var existing = new HashSet<string>();
        foreach (var chunk in ids.Chunk(LookupChunkSize))
        {
            var found = await context.RequestLogs
                .Where(l => chunk.Contains(l.Id))
                .Select(l => l.Id)
                .ToListAsync();
            existing.UnionWith(found);
        }

        return existing;
    }

    // Genera "{first}, {first+1}, ..." para un IN parametrizado (cada host viaja como parámetro, nunca como texto SQL).
    private static string HostParams(IReadOnlyCollection<string> hosts, int first)
    {
        if (hosts.Count == 0)
            throw new ArgumentException("Se requiere al menos un host.", nameof(hosts));

        return string.Join(", ", Enumerable.Range(first, hosts.Count).Select(i => $"{{{i}}}"));
    }

    private static FormattableString Sql(string format, object[] args)
    {
        return FormattableStringFactory.Create(format, args);
    }
}

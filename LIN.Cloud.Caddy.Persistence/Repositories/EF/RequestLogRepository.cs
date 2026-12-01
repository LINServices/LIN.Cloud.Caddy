using LIN.Cloud.Caddy.Persistence.Context;
using LIN.Cloud.Caddy.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Persistence.Repositories.EF;

internal class RequestLogRepository(AppDbContext context) : IRequestLogRepository
{
    // SQL Server admite ~2100 parámetros por consulta.
    private const int LookupChunkSize = 1000;

    public async Task<int> AddNewAsync(IReadOnlyCollection<RequestLogEntity> logs)
    {
        // Duplicados dentro del mismo lote.
        var unique = logs.GroupBy(l => l.Id).Select(g => g.First()).ToList();
        if (unique.Count == 0)
            return 0;

        // Un reintento cubre la carrera con otro lote concurrente que insertó los mismos eventos.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var existing = new HashSet<string>();
                foreach (var chunk in unique.Select(l => l.Id).Chunk(LookupChunkSize))
                {
                    var found = await context.RequestLogs
                        .Where(l => chunk.Contains(l.Id))
                        .Select(l => l.Id)
                        .ToListAsync();
                    existing.UnionWith(found);
                }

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

    public async Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime from, DateTime to, string? host = null)
    {
        var query = host is null
            ? context.Database.SqlQuery<HostTelemetrySummary>($"""
                SELECT Host,
                       COUNT_BIG(*) AS Total,
                       SUM(CASE WHEN Status BETWEEN 200 AND 299 THEN CAST(1 AS bigint) ELSE 0 END) AS Status2xx,
                       SUM(CASE WHEN Status BETWEEN 300 AND 399 THEN CAST(1 AS bigint) ELSE 0 END) AS Status3xx,
                       SUM(CASE WHEN Status BETWEEN 400 AND 499 THEN CAST(1 AS bigint) ELSE 0 END) AS Status4xx,
                       SUM(CASE WHEN Status >= 500 THEN CAST(1 AS bigint) ELSE 0 END) AS Status5xx,
                       AVG(DurationMs) AS AvgDurationMs,
                       MAX(DurationMs) AS MaxDurationMs,
                       SUM(Size) AS TotalBytes
                FROM RequestLogs
                WHERE Timestamp >= {from} AND Timestamp < {to}
                GROUP BY Host
                """)
            : context.Database.SqlQuery<HostTelemetrySummary>($"""
                SELECT Host,
                       COUNT_BIG(*) AS Total,
                       SUM(CASE WHEN Status BETWEEN 200 AND 299 THEN CAST(1 AS bigint) ELSE 0 END) AS Status2xx,
                       SUM(CASE WHEN Status BETWEEN 300 AND 399 THEN CAST(1 AS bigint) ELSE 0 END) AS Status3xx,
                       SUM(CASE WHEN Status BETWEEN 400 AND 499 THEN CAST(1 AS bigint) ELSE 0 END) AS Status4xx,
                       SUM(CASE WHEN Status >= 500 THEN CAST(1 AS bigint) ELSE 0 END) AS Status5xx,
                       AVG(DurationMs) AS AvgDurationMs,
                       MAX(DurationMs) AS MaxDurationMs,
                       SUM(Size) AS TotalBytes
                FROM RequestLogs
                WHERE Host = {host} AND Timestamp >= {from} AND Timestamp < {to}
                GROUP BY Host
                """);

        return await query.ToListAsync();
    }

    public async Task<List<TelemetryBucket>> GetTimelineAsync(string host, DateTime from, DateTime to, int bucketMinutes)
    {
        return await context.Database.SqlQuery<TelemetryBucket>($"""
            SELECT b.Start,
                   COUNT_BIG(*) AS Total,
                   SUM(CASE WHEN r.Status BETWEEN 200 AND 299 THEN CAST(1 AS bigint) ELSE 0 END) AS Status2xx,
                   SUM(CASE WHEN r.Status BETWEEN 300 AND 399 THEN CAST(1 AS bigint) ELSE 0 END) AS Status3xx,
                   SUM(CASE WHEN r.Status BETWEEN 400 AND 499 THEN CAST(1 AS bigint) ELSE 0 END) AS Status4xx,
                   SUM(CASE WHEN r.Status >= 500 THEN CAST(1 AS bigint) ELSE 0 END) AS Status5xx,
                   AVG(r.DurationMs) AS AvgDurationMs,
                   MAX(r.DurationMs) AS MaxDurationMs
            FROM RequestLogs r
            CROSS APPLY (SELECT CAST(DATEADD(MINUTE, (DATEDIFF(MINUTE, 0, r.Timestamp) / {bucketMinutes}) * {bucketMinutes}, 0) AS datetime2) AS Start) b
            WHERE r.Host = {host} AND r.Timestamp >= {from} AND r.Timestamp < {to}
            GROUP BY b.Start
            """)
            .OrderBy(b => b.Start)
            .ToListAsync();
    }

    public async Task<List<StatusCount>> GetStatusCountsAsync(string host, DateTime from, DateTime to)
    {
        return await context.Database.SqlQuery<StatusCount>($"""
            SELECT Status,
                   COUNT_BIG(*) AS Total,
                   AVG(DurationMs) AS AvgDurationMs
            FROM RequestLogs
            WHERE Host = {host} AND Timestamp >= {from} AND Timestamp < {to}
            GROUP BY Status
            """)
            .OrderBy(s => s.Status)
            .ToListAsync();
    }

    // Borrado por lotes: transacciones cortas que no superan el timeout, por debajo del umbral de
    // escalado de bloqueos de SQL Server (5000 por objeto), así la ingesta sigue funcionando.
    private const int DeleteBatchSize = 4000;

    public async Task<int> DeleteOlderThanAsync(DateTime before, CancellationToken cancellationToken = default)
    {
        var total = 0;
        while (true)
        {
            var deleted = await context.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE TOP ({DeleteBatchSize}) FROM RequestLogs WHERE Timestamp < {before}", cancellationToken);

            total += deleted;
            if (deleted < DeleteBatchSize)
                return total;
        }
    }
}

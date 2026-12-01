using LIN.Cloud.Caddy.Persistence.Models;
using LIN.Cloud.Caddy.Services.Models;

namespace LIN.Cloud.Caddy.Services.Interfaces;

public interface ITelemetryService
{
    /// <summary>
    /// Procesa un lote de access logs de Caddy (NDJSON o arreglo JSON) y guarda los nuevos.
    /// Es idempotente: reenviar el mismo lote no duplica registros.
    /// </summary>
    Task<IngestResult> Ingest(string payload);

    Task<List<HostTelemetrySummary>> GetSummary(DateTime? from, DateTime? to);
    Task<HostTelemetrySummary?> GetHostSummary(string host, DateTime? from, DateTime? to);
    Task<(bool Success, string Message, List<TelemetryBucket> Data)> GetTimeline(string host, DateTime? from, DateTime? to, string? interval);
    Task<List<StatusCount>> GetStatusCounts(string host, DateTime? from, DateTime? to);

    /// <summary>
    /// Elimina los registros más antiguos que la retención configurada.
    /// </summary>
    Task<int> PurgeOld(int retentionDays, CancellationToken cancellationToken = default);
}

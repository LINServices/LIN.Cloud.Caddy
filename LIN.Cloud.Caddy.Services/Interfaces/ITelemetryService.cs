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

    // Los métodos siguientes reciben uno o varios hosts y los agregan como si fueran uno solo
    // (p. ej. app.com y www.app.com). Message trae el error de validación cuando Success es false.

    /// <summary>Resumen del grupo. Data es null si no hubo solicitudes en el rango.</summary>
    Task<(bool Success, string Message, HostTelemetrySummary? Data)> GetHostSummary(IEnumerable<string> hosts, DateTime? from, DateTime? to);
    Task<(bool Success, string Message, List<TelemetryBucket> Data)> GetTimeline(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? interval);
    Task<(bool Success, string Message, List<StatusCount> Data)> GetStatusCounts(IEnumerable<string> hosts, DateTime? from, DateTime? to);

    /// <summary>
    /// Elimina los registros más antiguos que la retención configurada.
    /// </summary>
    Task<int> PurgeOld(int retentionDays, CancellationToken cancellationToken = default);
}

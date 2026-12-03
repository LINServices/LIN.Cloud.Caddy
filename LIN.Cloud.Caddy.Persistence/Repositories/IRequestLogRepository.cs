using LIN.Cloud.Caddy.Persistence.Dtos;
using LIN.Cloud.Caddy.Persistence.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface IRequestLogRepository
{
    /// <summary>
    /// Inserta los eventos que aún no existan (idempotente). Devuelve cuántos se insertaron.
    /// </summary>
    Task<int> AddNewAsync(IReadOnlyCollection<RequestLogEntity> logs);

    /// <summary>
    /// Resumen por host de todos los hosts.
    /// </summary>
    Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime from, DateTime to);

    /// <summary>
    /// Resumen de un grupo de hosts tratados como uno solo (Host queda vacío).
    /// </summary>
    Task<HostTelemetrySummary> GetGroupSummaryAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to);

    /// <summary>
    /// Serie temporal de un grupo de hosts tratados como uno solo.
    /// </summary>
    /// <param name="bucketMinutes">Tamaño de cada intervalo en minutos.</param>
    Task<List<TelemetryBucket>> GetTimelineAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to, int bucketMinutes);

    /// <summary>
    /// Respuestas por código de estado de un grupo de hosts tratados como uno solo.
    /// </summary>
    Task<List<StatusCount>> GetStatusCountsAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to);

    /// <summary>
    /// Elimina registros anteriores a la fecha indicada. Devuelve cuántos se eliminaron.
    /// </summary>
    Task<int> DeleteOlderThanAsync(DateTime before, CancellationToken cancellationToken = default);
}

using LIN.Cloud.Caddy.Persistence.Models;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface IRequestLogRepository
{
    /// <summary>
    /// Inserta los eventos que aún no existan (idempotente). Devuelve cuántos se insertaron.
    /// </summary>
    Task<int> AddNewAsync(IReadOnlyCollection<RequestLogEntity> logs);

    Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime from, DateTime to, string? host = null);

    /// <param name="bucketMinutes">Tamaño de cada intervalo en minutos.</param>
    Task<List<TelemetryBucket>> GetTimelineAsync(string host, DateTime from, DateTime to, int bucketMinutes);

    Task<List<StatusCount>> GetStatusCountsAsync(string host, DateTime from, DateTime to);

    /// <summary>
    /// Elimina registros anteriores a la fecha indicada. Devuelve cuántos se eliminaron.
    /// </summary>
    Task<int> DeleteOlderThanAsync(DateTime before, CancellationToken cancellationToken = default);
}

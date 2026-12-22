using LIN.Cloud.Caddy.Models.Dtos.Telemetry;
using LIN.Cloud.Caddy.Models.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface IRequestLogRepository
{
    /// <summary>
    /// Inserta los eventos que aún no existan (idempotente). Devuelve cuántos se insertaron.
    /// </summary>
    Task<int> AddNewAsync(IReadOnlyCollection<RequestLogEntity> logs);

    /// <summary>
    /// Resumen de cada host con solicitudes en el rango (from inclusivo, to exclusivo).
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
    /// Solicitudes de un grupo de hosts agrupadas por método y ruta, ordenadas por cantidad (desc). Excluye filas sin ruta.
    /// </summary>
    /// <param name="search">Texto que debe contener la ruta (sin comodines; se escapa); null para no filtrar.</param>
    /// <param name="top">Cantidad máxima de grupos a devolver.</param>
    Task<List<RouteTelemetry>> GetRoutesAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to, string? search, int top);

    /// <summary>
    /// Filas sin ruta calculada (relleno de datos anteriores a la columna Path).
    /// </summary>
    Task<List<RequestLogUri>> GetWithoutPathAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asigna la misma ruta a las filas indicadas. Devuelve cuántas se actualizaron.
    /// </summary>
    Task<int> SetPathAsync(string path, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// Solicitudes de un grupo de hosts agrupadas por país (incluye "ZZ" y null), ordenadas por cantidad (desc).
    /// </summary>
    Task<List<CountryTelemetry>> GetCountriesAsync(IReadOnlyCollection<string> hosts, DateTime from, DateTime to);

    /// <summary>
    /// Filas sin país calculado, las más recientes primero (relleno de datos anteriores a la columna Country).
    /// </summary>
    Task<List<RequestLogIp>> GetWithoutCountryAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asigna la ubicación a las filas indicadas que sigan sin país. Devuelve cuántas se actualizaron.
    /// </summary>
    Task<int> SetGeoAsync(IReadOnlyCollection<RequestLogGeo> locations, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elimina registros anteriores a la fecha indicada. Devuelve cuántos se eliminaron.
    /// </summary>
    Task<int> DeleteOlderThanAsync(DateTime before, CancellationToken cancellationToken = default);
}

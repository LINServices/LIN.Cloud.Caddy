using LIN.Cloud.Caddy.Models.Dtos.Telemetry;
using LIN.Cloud.Caddy.Models.Results;

namespace LIN.Cloud.Caddy.Services.Services.Telemetry;

public interface ITelemetryService
{
    /// <summary>
    /// Procesa un lote de access logs de Caddy (NDJSON o arreglo JSON) y guarda los nuevos.
    /// Es idempotente: reenviar el mismo lote no duplica registros.
    /// </summary>
    /// <param name="payload">Contenido del lote.</param>
    Task<IngestResult> IngestAsync(string payload);

    /// <summary>
    /// Obtiene el resumen por host en el rango (por defecto, las últimas 24 horas), ordenado por total de solicitudes.
    /// </summary>
    /// <param name="from">Inicio del rango; sin zona horaria se interpreta como UTC.</param>
    /// <param name="to">Fin del rango; sin zona horaria se interpreta como UTC.</param>
    Task<List<HostTelemetrySummary>> GetSummaryAsync(DateTime? from, DateTime? to);

    /// <summary>
    /// Obtiene el resumen de un grupo de hosts agregados como uno solo (p. ej. app.com y www.app.com).
    /// El valor es null si no hubo solicitudes en el rango.
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango.</param>
    Task<Result<HostTelemetrySummary?>> GetHostSummaryAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to);

    /// <summary>
    /// Obtiene la línea de tiempo de un grupo de hosts agregados como uno solo.
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango.</param>
    /// <param name="interval">Tamaño de cada intervalo (1m, 5m, 15m, 1h, 6h, 1d, minute, hour, day); por defecto una hora.</param>
    Task<Result<List<TelemetryBucket>>> GetTimelineAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? interval);

    /// <summary>
    /// Obtiene el conteo por código de estado de un grupo de hosts agregados como uno solo.
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango.</param>
    Task<Result<List<StatusCount>>> GetStatusCountsAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to);

    /// <summary>
    /// Obtiene las solicitudes de un grupo de hosts agrupadas por método y ruta, ordenadas por cantidad.
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango; como máximo 31 días después del inicio.</param>
    /// <param name="search">Texto que debe contener la ruta; vacío o null para no filtrar.</param>
    /// <param name="top">Máximo de rutas (1 a 500); por defecto 100.</param>
    Task<Result<List<RouteTelemetry>>> GetRoutesAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to, string? search, int? top);

    /// <summary>
    /// Obtiene las solicitudes de un grupo de hosts agrupadas por país (incluye "ZZ" sin ubicación y null pendientes), ordenadas por cantidad.
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango; como máximo 31 días después del inicio.</param>
    Task<Result<List<CountryTelemetry>>> GetCountriesAsync(IEnumerable<string> hosts, DateTime? from, DateTime? to);

    /// <summary>
    /// Calcula la ruta de un lote de filas antiguas. Devuelve cuántas filas se procesaron (0 = no queda nada).
    /// </summary>
    /// <param name="batchSize">Cantidad máxima de filas del lote.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    Task<int> BackfillPathsAsync(int batchSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calcula la ubicación de un lote de filas antiguas. Devuelve cuántas filas se actualizaron (0 = no queda nada).
    /// Requiere la base GeoIP: sin ella las filas quedarían marcadas como sin ubicación.
    /// </summary>
    /// <param name="batchSize">Cantidad máxima de filas del lote.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    Task<int> BackfillLocationsAsync(int batchSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elimina los registros más antiguos que la retención configurada.
    /// </summary>
    /// <param name="retentionDays">Días de retención.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    Task<int> PurgeOldAsync(int retentionDays, CancellationToken cancellationToken = default);
}

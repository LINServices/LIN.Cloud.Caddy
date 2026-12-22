using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Results;

namespace LIN.Cloud.Caddy.Services.Services.Routes;

public interface ITcpRouteService
{
    /// <summary>
    /// Registra (o actualiza) un servicio TCP en la base de datos y lo sincroniza con Caddy (layer4).
    /// </summary>
    /// <param name="id">ID único del registro.</param>
    /// <param name="listenPort">Puerto público donde escuchará Caddy.</param>
    /// <param name="host">Host (SNI) que enruta al servicio; vacío o null = cualquier conexión en el puerto.</param>
    /// <param name="port">Puerto del servicio destino.</param>
    /// <param name="target">IP o host del servicio destino.</param>
    /// <param name="protocol">Etiqueta informativa (postgres, mongo, redis...).</param>
    /// <param name="terminateTls">true: Caddy termina el TLS con su certificado (requiere host); false: passthrough.</param>
    /// <param name="isActive">Indica si el servicio debe estar activo.</param>
    /// <param name="managedCertificate">true: el certificado lo gestiona una política de api/Certificates y el host no entra en la política 0.</param>
    Task<Result<string>> CreateRegistrationAsync(string id, int listenPort, string? host, int port, string target, string protocol, bool terminateTls = false, bool isActive = true, bool managedCertificate = false);

    /// <summary>
    /// Actualiza el estado activo/inactivo de un servicio TCP y sincroniza con Caddy.
    /// </summary>
    /// <param name="id">ID del registro.</param>
    /// <param name="isActive">Nuevo estado.</param>
    Task<Result<string>> UpdateStateAsync(string id, bool isActive);

    /// <summary>
    /// Elimina un servicio TCP de la base de datos y de Caddy.
    /// </summary>
    /// <param name="id">ID del registro a eliminar.</param>
    Task<Result<string>> DeleteRegistrationAsync(string id);

    /// <summary>
    /// Lista los servicios TCP registrados.
    /// </summary>
    Task<List<TcpRouteEntity>> GetAllAsync();

    /// <summary>
    /// Restaura el app layer4 de Caddy a partir de los registros activos de la base de datos. Devuelve cuántos servers se cargaron.
    /// </summary>
    Task<Result<int>> RestoreAllAsync();
}

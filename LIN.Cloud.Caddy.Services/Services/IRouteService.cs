namespace LIN.Cloud.Caddy.Services.Services;

public interface IRouteService
{
    /// <summary>
    /// Crea (o actualiza por Id) un registro de ruta en la base de datos y lo sincroniza con Caddy.
    /// Si Caddy falla, el registro se revierte.
    /// </summary>
    /// <param name="id">ID único del registro.</param>
    /// <param name="host">Host o dominio de la ruta.</param>
    /// <param name="port">Puerto del servicio destino.</param>
    /// <param name="target">IP o host del servicio destino.</param>
    /// <param name="isActive">Indica si la ruta debe estar activa.</param>
    /// <param name="owner">Dueño lógico de la ruta (por ejemplo "res:{id}"); null para rutas de plataforma.</param>
    Task<(bool success, string message)> CreateRegistration(string id, string host, int port, string target, bool isActive = true, string? owner = null);

    /// <summary>
    /// Actualiza el estado activo/inactivo de un registro y sincroniza con Caddy.
    /// </summary>
    /// <param name="id">ID del registro.</param>
    /// <param name="isActive">Nuevo estado.</param>
    Task<(bool success, string message)> UpdateState(string id, bool isActive);

    /// <summary>
    /// Elimina un registro de ruta de Caddy y de la base de datos. Idempotente: un registro inexistente responde éxito.
    /// Si Caddy falla, el registro se conserva.
    /// </summary>
    /// <param name="id">ID del registro a eliminar.</param>
    Task<(bool success, string message)> DeleteRegistration(string id);

    /// <summary>
    /// Restaura toda la configuración de Caddy basándose en los registros de la base de datos.
    /// </summary>
    Task<(bool success, int count)> RestoreAll();

    /// <summary>
    /// Obtiene la versión de Caddy.
    /// </summary>
    Task<string> GetCaddyVersion();
}

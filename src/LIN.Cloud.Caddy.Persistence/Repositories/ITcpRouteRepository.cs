using LIN.Cloud.Caddy.Models.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface ITcpRouteRepository
{
    /// <summary>
    /// Obtiene todos los servicios TCP, incluidos los inactivos.
    /// </summary>
    Task<IEnumerable<TcpRouteEntity>> GetAllAsync();

    /// <summary>
    /// Obtiene un servicio TCP por su identificador. Devuelve null si no existe.
    /// </summary>
    Task<TcpRouteEntity?> GetByIdAsync(string id);

    /// <summary>
    /// Obtiene los servicios TCP que comparten el puerto público indicado.
    /// </summary>
    Task<IEnumerable<TcpRouteEntity>> GetAllByListenPortAsync(int listenPort);

    /// <summary>
    /// Agrega un servicio TCP al contexto; no se persiste hasta llamar a <see cref="SaveChangesAsync"/>.
    /// </summary>
    Task AddAsync(TcpRouteEntity route);

    /// <summary>
    /// Marca el servicio TCP para eliminación. No hace nada si no existe.
    /// </summary>
    Task DeleteAsync(string id);

    /// <summary>
    /// Activa o desactiva el servicio TCP. No hace nada si no existe.
    /// </summary>
    Task UpdateStateAsync(string id, bool isActive);

    /// <summary>
    /// Persiste los cambios pendientes del contexto.
    /// </summary>
    Task SaveChangesAsync();
}

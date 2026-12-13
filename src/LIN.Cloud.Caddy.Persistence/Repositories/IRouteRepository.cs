using LIN.Cloud.Caddy.Persistence.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface IRouteRepository
{
    Task<IEnumerable<RouteEntity>> GetAllAsync();

    Task<IEnumerable<RouteEntity>> GetAllByHostAsync(string host);

    /// <summary>
    /// Obtiene una ruta por su identificador. Devuelve null si no existe.
    /// </summary>
    Task<RouteEntity?> GetByIdAsync(string id);

    /// <summary>
    /// Obtiene la primera ruta asociada al host. Devuelve null si no hay ninguna.
    /// </summary>
    Task<RouteEntity?> GetByHostAsync(string host);

    /// <summary>
    /// Agrega una ruta al contexto; no se persiste hasta llamar a <see cref="SaveChangesAsync"/>.
    /// </summary>
    Task AddAsync(RouteEntity route);

    /// <summary>
    /// Marca la ruta para eliminación. No hace nada si no existe.
    /// </summary>
    Task DeleteAsync(string id);

    /// <summary>
    /// Activa o desactiva la ruta. No hace nada si no existe.
    /// </summary>
    Task UpdateStateAsync(string id, bool isActive);

    Task SaveChangesAsync();
}

using LIN.Cloud.Caddy.Models.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface IRouteRepository
{
    /// <summary>
    /// Obtiene todas las rutas, incluidas las inactivas.
    /// </summary>
    Task<IEnumerable<RouteEntity>> GetAllAsync();

    /// <summary>
    /// Obtiene todas las rutas asociadas al host, incluidas las inactivas.
    /// </summary>
    Task<IEnumerable<RouteEntity>> GetAllByHostAsync(string host);

    /// <summary>
    /// Obtiene una ruta por su identificador. Devuelve null si no existe.
    /// </summary>
    Task<RouteEntity?> GetByIdAsync(string id);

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

    /// <summary>
    /// Persiste los cambios pendientes del contexto.
    /// </summary>
    Task SaveChangesAsync();
}

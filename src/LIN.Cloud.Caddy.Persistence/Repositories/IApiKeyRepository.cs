using LIN.Cloud.Caddy.Models.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface IApiKeyRepository
{
    /// <summary>
    /// Obtiene todas las API keys, incluidas las inactivas.
    /// </summary>
    Task<IEnumerable<ApiKeyEntity>> GetAllAsync();

    /// <summary>
    /// Obtiene una API key por su valor. Devuelve null si no existe.
    /// </summary>
    Task<ApiKeyEntity?> GetByKeyAsync(string key);

    /// <summary>
    /// Agrega una API key al contexto; no se persiste hasta llamar a <see cref="SaveChangesAsync"/>.
    /// </summary>
    Task AddAsync(ApiKeyEntity apiKey);

    /// <summary>
    /// Indica si existe al menos una API key registrada.
    /// </summary>
    Task<bool> AnyAsync();

    /// <summary>
    /// Persiste los cambios pendientes del contexto.
    /// </summary>
    Task SaveChangesAsync();
}

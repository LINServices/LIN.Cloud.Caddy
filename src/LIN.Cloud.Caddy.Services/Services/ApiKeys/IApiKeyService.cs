using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Results;

namespace LIN.Cloud.Caddy.Services.Services.ApiKeys;

public interface IApiKeyService
{
    /// <summary>
    /// Genera una nueva clave de API. Falla si no se indica descripción.
    /// </summary>
    /// <param name="description">Descripción del propósito de la clave.</param>
    Task<Result<ApiKeyEntity>> GenerateKeyAsync(string description);

    /// <summary>
    /// Obtiene todas las claves de API registradas.
    /// </summary>
    Task<List<ApiKeyEntity>> GetAllKeysAsync();

    /// <summary>
    /// Obtiene una clave de API por su valor. Devuelve null si no existe o está desactivada.
    /// </summary>
    /// <param name="key">La clave de API recibida.</param>
    Task<ApiKeyEntity?> GetActiveKeyAsync(string key);

    /// <summary>
    /// Desactiva una clave de API existente. Falla si no existe.
    /// </summary>
    /// <param name="key">La clave de API a desactivar.</param>
    Task<Result<string>> DeactivateKeyAsync(string key);
}

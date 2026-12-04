using LIN.Cloud.Caddy.Persistence.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface ICertificatePolicyRepository
{
    Task<IReadOnlyList<CertificatePolicyEntity>> GetAllAsync();

    /// <summary>
    /// Obtiene una política de certificados por su identificador. Devuelve null si no existe.
    /// </summary>
    Task<CertificatePolicyEntity?> GetByIdAsync(string id);

    /// <summary>
    /// Agrega una política al contexto; no se persiste hasta llamar a <see cref="SaveChangesAsync"/>.
    /// </summary>
    Task AddAsync(CertificatePolicyEntity policy);

    /// <summary>
    /// Marca la política para eliminación. No hace nada si no existe.
    /// </summary>
    Task DeleteAsync(string id);

    Task SaveChangesAsync();
}

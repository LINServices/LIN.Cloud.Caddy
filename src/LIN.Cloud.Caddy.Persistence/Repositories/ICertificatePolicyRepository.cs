using LIN.Cloud.Caddy.Models.Entities;

namespace LIN.Cloud.Caddy.Persistence.Repositories;

public interface ICertificatePolicyRepository
{
    /// <summary>
    /// Obtiene todas las políticas de certificados, ordenadas por identificador.
    /// </summary>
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

    /// <summary>
    /// Persiste los cambios pendientes del contexto.
    /// </summary>
    Task SaveChangesAsync();
}

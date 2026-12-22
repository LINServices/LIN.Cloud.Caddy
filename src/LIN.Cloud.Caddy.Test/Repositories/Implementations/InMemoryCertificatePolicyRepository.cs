using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;

namespace LIN.Cloud.Caddy.Test.Repositories.Implementations;

// Repositorio en memoria: las entidades devueltas son las mismas instancias (como las que sigue EF).
internal class InMemoryCertificatePolicyRepository : ICertificatePolicyRepository
{
    public List<CertificatePolicyEntity> Rows { get; } = [];

    public Task<IReadOnlyList<CertificatePolicyEntity>> GetAllAsync()
    {
        return Task.FromResult<IReadOnlyList<CertificatePolicyEntity>>([.. Rows.OrderBy(p => p.Id)]);
    }

    public Task<CertificatePolicyEntity?> GetByIdAsync(string id)
    {
        return Task.FromResult(Rows.FirstOrDefault(p => p.Id == id));
    }

    public Task AddAsync(CertificatePolicyEntity policy)
    {
        Rows.Add(policy);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id)
    {
        Rows.RemoveAll(p => p.Id == id);
        return Task.CompletedTask;
    }

    public Task SaveChangesAsync()
    {
        return Task.CompletedTask;
    }
}

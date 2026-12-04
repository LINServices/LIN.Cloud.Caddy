using LIN.Cloud.Caddy.Persistence.Context;
using LIN.Cloud.Caddy.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Persistence.Repositories.Implementations;

internal class CertificatePolicyRepository(AppDbContext context) : ICertificatePolicyRepository
{
    public async Task<IReadOnlyList<CertificatePolicyEntity>> GetAllAsync()
    {
        return await context.CertificatePolicies.OrderBy(p => p.Id).ToListAsync();
    }

    public async Task<CertificatePolicyEntity?> GetByIdAsync(string id)
    {
        return await context.CertificatePolicies.FindAsync(id);
    }

    public async Task AddAsync(CertificatePolicyEntity policy)
    {
        await context.CertificatePolicies.AddAsync(policy);
    }

    public async Task DeleteAsync(string id)
    {
        var policy = await context.CertificatePolicies.FindAsync(id);
        if (policy is not null)
            context.CertificatePolicies.Remove(policy);
    }

    public async Task SaveChangesAsync()
    {
        await context.SaveChangesAsync();
    }
}

using LIN.Cloud.Caddy.Persistence.Context;
using LIN.Cloud.Caddy.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Persistence.Repositories.Implementations;

internal class RouteRepository(AppDbContext context) : IRouteRepository
{
    public async Task<IEnumerable<RouteEntity>> GetAllAsync()
    {
        return await context.Routes.ToListAsync();
    }

    public async Task<RouteEntity?> GetByIdAsync(string id)
    {
        return await context.Routes.FindAsync(id);
    }

    public async Task<IEnumerable<RouteEntity>> GetAllByHostAsync(string host)
    {
        return await context.Routes.Where(r => r.Host == host).ToListAsync();
    }

    public async Task<RouteEntity?> GetByHostAsync(string host)
    {
        return await context.Routes.FirstOrDefaultAsync(r => r.Host == host);
    }

    public async Task AddAsync(RouteEntity route)
    {
        await context.Routes.AddAsync(route);
    }

    public async Task DeleteAsync(string id)
    {
        var route = await context.Routes.FindAsync(id);
        if (route is not null)
            context.Routes.Remove(route);
    }

    public async Task UpdateStateAsync(string id, bool isActive)
    {
        var route = await context.Routes.FindAsync(id);
        if (route is not null)
            route.IsActive = isActive;
    }

    public async Task SaveChangesAsync()
    {
        await context.SaveChangesAsync();
    }
}

using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Persistence.Constants;
using LIN.Cloud.Caddy.Persistence.Context;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Persistence.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LIN.Cloud.Caddy.Persistence.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));

        services.AddScoped<IRouteRepository, RouteRepository>();
        services.AddScoped<ITcpRouteRepository, TcpRouteRepository>();
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IRequestLogRepository, RequestLogRepository>();
        services.AddScoped<ICertificatePolicyRepository, CertificatePolicyRepository>();

        return services;
    }

    public static async Task InitializePersistenceAsync(this IServiceProvider serviceProvider, string defaultApiKey)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var apiKeyRepository = scope.ServiceProvider.GetRequiredService<IApiKeyRepository>();

        await context.Database.EnsureCreatedAsync();
        await UpdateSchemaAsync(context);
        await AddDefaultApiKeyAsync(apiKeyRepository, defaultApiKey);
    }

    // EnsureCreated no agrega tablas ni columnas nuevas a una base de datos existente.
    private static async Task UpdateSchemaAsync(AppDbContext context)
    {
        foreach (var script in SchemaScripts.InExecutionOrder)
            await context.Database.ExecuteSqlRawAsync(script);
    }

    private static async Task AddDefaultApiKeyAsync(IApiKeyRepository apiKeyRepository, string defaultApiKey)
    {
        if (await apiKeyRepository.AnyAsync())
            return;

        await apiKeyRepository.AddAsync(new ApiKeyEntity
        {
            Key = defaultApiKey,
            Description = "Default Initial Key",
            IsActive = true
        });
        await apiKeyRepository.SaveChangesAsync();
    }
}

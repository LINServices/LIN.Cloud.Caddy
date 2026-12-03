using LIN.Cloud.Caddy.Persistence.Context;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Persistence.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LIN.Cloud.Caddy.Persistence.Extensions;

public static class ServiceCollectionExtensions
{
    private const string TcpRoutesSchemaSql = @"
IF OBJECT_ID(N'[TcpRoutes]', N'U') IS NULL
BEGIN
    CREATE TABLE [TcpRoutes] (
        [Id]         nvarchar(450) NOT NULL,
        [ListenPort] int           NOT NULL,
        [Host]       nvarchar(450) NOT NULL CONSTRAINT [DF_TcpRoutes_Host] DEFAULT N'',
        [TerminateTls] bit         NOT NULL CONSTRAINT [DF_TcpRoutes_TerminateTls] DEFAULT 0,
        [Target]     nvarchar(max) NOT NULL,
        [Port]       int           NOT NULL,
        [Protocol]   nvarchar(max) NOT NULL,
        [CreatedAt]  datetime2     NOT NULL,
        [IsActive]   bit           NOT NULL,
        CONSTRAINT [PK_TcpRoutes] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_TcpRoutes_ListenPort_Host] ON [TcpRoutes] ([ListenPort], [Host]);
END
ELSE IF COL_LENGTH(N'TcpRoutes', N'Host') IS NULL
BEGIN
    ALTER TABLE [TcpRoutes] ADD [Host] nvarchar(450) NOT NULL CONSTRAINT [DF_TcpRoutes_Host] DEFAULT N'';
    DROP INDEX [IX_TcpRoutes_ListenPort] ON [TcpRoutes];
    CREATE UNIQUE INDEX [IX_TcpRoutes_ListenPort_Host] ON [TcpRoutes] ([ListenPort], [Host]);
END
IF COL_LENGTH(N'TcpRoutes', N'TerminateTls') IS NULL
    ALTER TABLE [TcpRoutes] ADD [TerminateTls] bit NOT NULL CONSTRAINT [DF_TcpRoutes_TerminateTls] DEFAULT 0;";

    // Dueño lógico de la ruta (D17); nullable porque las rutas existentes no tienen dueño.
    private const string RoutesOwnerSchemaSql = @"
IF COL_LENGTH(N'Routes', N'Owner') IS NULL
    ALTER TABLE [Routes] ADD [Owner] nvarchar(200) NULL;";

    private const string RequestLogsSchemaSql = @"
IF OBJECT_ID(N'[RequestLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [RequestLogs] (
        [Id]         nvarchar(64)   NOT NULL,
        [Timestamp]  datetime2      NOT NULL,
        [Host]       nvarchar(255)  NOT NULL,
        [Method]     nvarchar(16)   NOT NULL,
        [Uri]        nvarchar(2048) NOT NULL,
        [Status]     int            NOT NULL,
        [DurationMs] float          NOT NULL,
        [Size]       bigint         NOT NULL,
        [RemoteIp]   nvarchar(64)   NOT NULL,
        CONSTRAINT [PK_RequestLogs] PRIMARY KEY NONCLUSTERED ([Id])
    );
    CREATE CLUSTERED INDEX [IX_RequestLogs_Timestamp] ON [RequestLogs] ([Timestamp]);
    CREATE INDEX [IX_RequestLogs_Host_Timestamp] ON [RequestLogs] ([Host], [Timestamp]) INCLUDE ([Status], [DurationMs], [Size]);
END";

    public static IServiceCollection AddPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));

        services.AddScoped<IRouteRepository, RouteRepository>();
        services.AddScoped<ITcpRouteRepository, TcpRouteRepository>();
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IRequestLogRepository, RequestLogRepository>();

        return services;
    }

    public static async Task InitializePersistence(this IServiceProvider serviceProvider, string defaultApiKey)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var apiKeyRepository = scope.ServiceProvider.GetRequiredService<IApiKeyRepository>();

        context.Database.EnsureCreated();

        // EnsureCreated no agrega tablas ni columnas nuevas a una base de datos existente.
        await context.Database.ExecuteSqlRawAsync(TcpRoutesSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RoutesOwnerSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RequestLogsSchemaSql);

        if (!await apiKeyRepository.AnyAsync())
        {
            await apiKeyRepository.AddAsync(new ApiKeyEntity
            {
                Key = defaultApiKey,
                Description = "Default Initial Key",
                IsActive = true
            });
            await apiKeyRepository.SaveChangesAsync();
        }
    }
}

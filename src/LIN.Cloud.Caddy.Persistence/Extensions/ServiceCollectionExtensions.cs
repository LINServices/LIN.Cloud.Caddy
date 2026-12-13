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

    // Certificado gestionado por api/Certificates (D13); las rutas existentes quedan en false.
    private const string TcpRoutesManagedCertificateSchemaSql = @"
IF COL_LENGTH(N'TcpRoutes', N'ManagedCertificate') IS NULL
    ALTER TABLE [TcpRoutes] ADD [ManagedCertificate] bit NOT NULL CONSTRAINT [DF_TcpRoutes_ManagedCertificate] DEFAULT 0;";

    // Políticas de certificados adicionales a la de plataforma (D11).
    private const string CertificatePoliciesSchemaSql = @"
IF OBJECT_ID(N'[CertificatePolicies]', N'U') IS NULL
BEGIN
    CREATE TABLE [CertificatePolicies] (
        [Id]              nvarchar(100) NOT NULL,
        [Kind]            int           NOT NULL,
        [SubjectsJson]    nvarchar(max) NOT NULL,
        [ChallengeDomain] nvarchar(253) NULL,
        [Owner]           nvarchar(100) NULL,
        [CreatedAt]       datetime2     NOT NULL CONSTRAINT [DF_CertificatePolicies_CreatedAt] DEFAULT SYSUTCDATETIME(),
        [UpdatedAt]       datetime2     NOT NULL CONSTRAINT [DF_CertificatePolicies_UpdatedAt] DEFAULT SYSUTCDATETIME(),
        CONSTRAINT [PK_CertificatePolicies] PRIMARY KEY ([Id])
    );
END";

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

    // Ruta normalizada; nullable porque las filas existentes se rellenan en segundo plano.
    private const string RequestLogsPathSchemaSql = @"
IF COL_LENGTH(N'RequestLogs', N'Path') IS NULL
    ALTER TABLE [RequestLogs] ADD [Path] nvarchar(512) NULL;";

    // Va en una llamada aparte: el lote del índice no compila si la columna Path aún no existe.
    private const string RequestLogsRouteIndexSql = @"
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RequestLogs_Host_Timestamp_Route' AND object_id = OBJECT_ID(N'[RequestLogs]'))
    CREATE INDEX [IX_RequestLogs_Host_Timestamp_Route] ON [RequestLogs] ([Host], [Timestamp]) INCLUDE ([Path], [Method], [Status], [DurationMs]);";

    // Ubicación de la IP; nullable porque las filas existentes se rellenan en segundo plano.
    private const string RequestLogsGeoSchemaSql = @"
IF COL_LENGTH(N'RequestLogs', N'Country') IS NULL
    ALTER TABLE [RequestLogs] ADD [Country] char(2) NULL, [Region] nvarchar(128) NULL, [City] nvarchar(128) NULL;";

    // Va en una llamada aparte: el lote del índice no compila si la columna Country aún no existe.
    private const string RequestLogsGeoIndexSql = @"
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RequestLogs_Host_Timestamp_Geo' AND object_id = OBJECT_ID(N'[RequestLogs]'))
    CREATE INDEX [IX_RequestLogs_Host_Timestamp_Geo] ON [RequestLogs] ([Host], [Timestamp]) INCLUDE ([Country]);";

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

    public static async Task InitializePersistence(this IServiceProvider serviceProvider, string defaultApiKey)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var apiKeyRepository = scope.ServiceProvider.GetRequiredService<IApiKeyRepository>();

        context.Database.EnsureCreated();

        // EnsureCreated no agrega tablas ni columnas nuevas a una base de datos existente.
        await context.Database.ExecuteSqlRawAsync(TcpRoutesSchemaSql);
        await context.Database.ExecuteSqlRawAsync(TcpRoutesManagedCertificateSchemaSql);
        await context.Database.ExecuteSqlRawAsync(CertificatePoliciesSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RoutesOwnerSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RequestLogsSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RequestLogsPathSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RequestLogsRouteIndexSql);
        await context.Database.ExecuteSqlRawAsync(RequestLogsGeoSchemaSql);
        await context.Database.ExecuteSqlRawAsync(RequestLogsGeoIndexSql);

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

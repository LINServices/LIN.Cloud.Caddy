using LIN.Cloud.Caddy.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Persistence.Context;

internal class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<RouteEntity> Routes => Set<RouteEntity>();
    public DbSet<TcpRouteEntity> TcpRoutes => Set<TcpRouteEntity>();
    public DbSet<ApiKeyEntity> ApiKeys => Set<ApiKeyEntity>();
    public DbSet<RequestLogEntity> RequestLogs => Set<RequestLogEntity>();
    public DbSet<CertificatePolicyEntity> CertificatePolicies => Set<CertificatePolicyEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<RouteEntity>().HasIndex(r => r.Host);

        modelBuilder.Entity<TcpRouteEntity>()
            .HasIndex(r => new { r.ListenPort, r.Host })
            .IsUnique();

        // Mismo esquema que CertificatePoliciesSchemaSql de ServiceCollectionExtensions (bases existentes).
        var certificatePolicies = modelBuilder.Entity<CertificatePolicyEntity>();
        certificatePolicies.Property(p => p.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        certificatePolicies.Property(p => p.UpdatedAt).HasDefaultValueSql("SYSUTCDATETIME()");

        // Mismo esquema que el script de ServiceCollectionExtensions (bases existentes): el Id es un hash
        // aleatorio, así que la tabla se agrupa por Timestamp (inserciones al final, sin page splits).
        var requestLogs = modelBuilder.Entity<RequestLogEntity>();
        requestLogs.HasKey(r => r.Id).IsClustered(false);
        requestLogs.HasIndex(r => r.Timestamp).IsClustered();
        requestLogs.HasIndex(r => new { r.Host, r.Timestamp })
            .IncludeProperties(r => new { r.Status, r.DurationMs, r.Size });
        requestLogs.HasIndex(r => new { r.Host, r.Timestamp }, "IX_RequestLogs_Host_Timestamp_Route")
            .IncludeProperties(r => new { r.Path, r.Method, r.Status, r.DurationMs });
        requestLogs.Property(r => r.Country).HasColumnType("char(2)").IsFixedLength();
        requestLogs.HasIndex(r => new { r.Host, r.Timestamp }, "IX_RequestLogs_Host_Timestamp_Geo")
            .IncludeProperties(r => r.Country);
    }
}

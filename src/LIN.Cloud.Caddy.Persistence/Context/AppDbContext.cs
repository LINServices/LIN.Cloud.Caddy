using LIN.Cloud.Caddy.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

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

        ConfigureCertificatePolicies(modelBuilder.Entity<CertificatePolicyEntity>());
        ConfigureRequestLogs(modelBuilder.Entity<RequestLogEntity>());
    }

    // Mismo esquema que SchemaScripts (bases existentes).
    private static void ConfigureCertificatePolicies(EntityTypeBuilder<CertificatePolicyEntity> certificatePolicies)
    {
        certificatePolicies.Property(p => p.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        certificatePolicies.Property(p => p.UpdatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
    }

    // Mismo esquema que SchemaScripts (bases existentes): el Id es un hash aleatorio, así que la tabla
    // se agrupa por Timestamp (inserciones al final, sin page splits).
    private static void ConfigureRequestLogs(EntityTypeBuilder<RequestLogEntity> requestLogs)
    {
        requestLogs.HasKey(r => r.Id).IsClustered(false);
        requestLogs.Property(r => r.Country).HasColumnType("char(2)").IsFixedLength();

        requestLogs.HasIndex(r => r.Timestamp).IsClustered();

        requestLogs.HasIndex(r => new { r.Host, r.Timestamp })
            .IncludeProperties(r => new { r.Status, r.DurationMs, r.Size });

        requestLogs.HasIndex(r => new { r.Host, r.Timestamp }, "IX_RequestLogs_Host_Timestamp_Route")
            .IncludeProperties(r => new { r.Path, r.Method, r.Status, r.DurationMs });

        requestLogs.HasIndex(r => new { r.Host, r.Timestamp }, "IX_RequestLogs_Host_Timestamp_Geo")
            .IncludeProperties(r => r.Country);
    }
}

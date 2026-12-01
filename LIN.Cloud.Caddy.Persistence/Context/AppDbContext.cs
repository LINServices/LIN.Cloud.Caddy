using LIN.Cloud.Caddy.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Persistence.Context;

internal class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<RouteEntity> Routes => Set<RouteEntity>();
    public DbSet<TcpRouteEntity> TcpRoutes => Set<TcpRouteEntity>();
    public DbSet<ApiKeyEntity> ApiKeys => Set<ApiKeyEntity>();
    public DbSet<RequestLogEntity> RequestLogs => Set<RequestLogEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Configuramos el índice en Host para búsquedas más rápidas
        modelBuilder.Entity<RouteEntity>()
            .HasIndex(r => r.Host);

        modelBuilder.Entity<TcpRouteEntity>()
            .HasIndex(r => new { r.ListenPort, r.Host })
            .IsUnique();

        // Mismo esquema que el script de ServiceRegistration (bases existentes): el Id es un hash
        // aleatorio, así que la tabla se agrupa por Timestamp (inserciones al final, sin page splits).
        var requestLogs = modelBuilder.Entity<RequestLogEntity>();
        requestLogs.HasKey(r => r.Id).IsClustered(false);
        requestLogs.HasIndex(r => r.Timestamp).IsClustered();
        requestLogs.HasIndex(r => new { r.Host, r.Timestamp })
            .IncludeProperties(r => new { r.Status, r.DurationMs, r.Size });
    }
}
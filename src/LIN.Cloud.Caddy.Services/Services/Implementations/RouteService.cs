using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos.Caddy;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

internal class RouteService(IRouteRepository repository, ICertificatePolicyRepository certificatePolicyRepository, ICaddyService caddyService) : IRouteService
{
    // Código de error: el host ya tiene una ruta con otro dueño (o una tiene dueño y la otra no).
    public const string HostOwnedByOther = "host_owned_by_other";

    // Código de error: la ruta exige dueño (Id custom_*) o el upsert intentaba borrar un dueño existente.
    public const string OwnerRequired = "owner_required";

    // Prefijo de Id de las rutas de dominios personalizados, que siempre exigen dueño.
    private const string CustomPrefix = "custom_";

    // Guardia de dueño (D17): en las reglas 1-3 no se toca ni la base de datos ni Caddy.
    public async Task<(bool success, string message)> CreateRegistration(string id, string host, int port, string target, bool isActive = true, string? owner = null)
    {
        // Un dueño vacío o en blanco equivale a no tener dueño.
        owner = string.IsNullOrWhiteSpace(owner) ? null : owner;

        // Regla 1: las rutas custom_ exigen dueño.
        if (owner is null && id.StartsWith(CustomPrefix, StringComparison.Ordinal))
            return (false, OwnerRequired);

        RouteEntity? existing;
        List<RouteEntity> others;
        string? ownershipError;
        try
        {
            (existing, others, ownershipError) = await CheckOwnership(id, host, owner);
        }
        catch (Exception ex)
        {
            return (false, $"Error al consultar la base de datos: {ex.Message}");
        }

        if (ownershipError is not null)
            return (false, ownershipError);

        // Copia de los valores previos para poder revertir el upsert si Caddy falla.
        var previous = existing is null ? null : new RouteEntity
        {
            Id = existing.Id,
            Host = existing.Host,
            Port = existing.Port,
            Target = existing.Target,
            IsActive = existing.IsActive,
            Owner = existing.Owner
        };

        var values = new RouteEntity
        {
            Id = id,
            Host = host,
            Port = port,
            Target = target,
            IsActive = isActive,
            Owner = owner
        };

        RouteEntity saved;
        try
        {
            saved = await SaveRegistration(existing, values);
        }
        catch (Exception ex)
        {
            return (false, $"Error al guardar en la base de datos: {ex.Message}");
        }

        // Rutas activas del host: las otras filas (ya leídas) más la que se acaba de guardar.
        var activeEntities = others.Append(saved).Where(e => e.IsActive).ToList();

        bool caddySuccess;
        try
        {
            caddySuccess = await SyncHost(host, activeEntities);
        }
        catch
        {
            caddySuccess = false;
        }

        if (caddySuccess)
            return (true, "Registro completado con éxito.");

        // Regla 4: revertir la fila para no dejar huérfanos en la base de datos.
        var reverted = await RevertRegistration(id, existing, previous);
        return reverted
            ? (false, "Falló la actualización en Caddy; se revirtió el registro en la base de datos.")
            : (false, "Falló la actualización en Caddy y no se pudo revertir el registro en la base de datos.");
    }

    public async Task<(bool success, string message)> UpdateState(string id, bool isActive)
    {
        var entity = await repository.GetByIdAsync(id);
        if (entity is null)
            return (false, "Registro no encontrado.");

        var host = entity.Host;

        await repository.UpdateStateAsync(id, isActive);
        await repository.SaveChangesAsync();

        var hostEntities = await repository.GetAllByHostAsync(host);
        var activeEntities = hostEntities.Where(e => e.IsActive).ToList();

        if (!await SyncHost(host, activeEntities))
            return (false, "Se actualizó el estado en la base de datos, pero falló la actualización en Caddy.");

        return (true, "Estado actualizado con éxito.");
    }

    // Baja idempotente: primero se republica el host sin la ruta (solo con las activas que quedan) y después se borra la
    // fila. Si Caddy falla, la fila se conserva y Caddy sigue como estaba; si falla el borrado de la fila, se vuelve a
    // publicar el host con la ruta para que base de datos y Caddy no diverjan. Una ruta inexistente cuenta como borrada.
    public async Task<(bool success, string message)> DeleteRegistration(string id)
    {
        var entity = await repository.GetByIdAsync(id);
        if (entity is null)
            return (true, "Registro no encontrado; no había nada que eliminar.");

        var host = entity.Host;
        var hostEntities = (await repository.GetAllByHostAsync(host)).ToList();
        var remaining = hostEntities.Where(e => e.Id != id && e.IsActive).ToList();

        bool caddySuccess;
        try
        {
            caddySuccess = await SyncHost(host, remaining);
        }
        catch
        {
            caddySuccess = false;
        }

        if (!caddySuccess)
            return (false, "Falló la actualización en Caddy; el registro se conserva.");

        try
        {
            await repository.DeleteAsync(id);
            await repository.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // Caddy ya no publica la ruta pero la fila sigue: se republica el host tal como estaba.
            var active = hostEntities.Where(e => e.IsActive).ToList();

            try
            {
                await SyncHost(host, active);
            }
            catch
            {
                // RestoreAll lo dejará coherente con la base de datos.
            }

            return (false, $"Error al eliminar de la base de datos: {ex.Message}");
        }

        return (true, "Eliminación exitosa.");
    }

    public async Task<(bool success, int count)> RestoreAll()
    {
        var entities = (await repository.GetAllAsync()).ToList();
        var policies = await certificatePolicyRepository.GetAllAsync();

        // Sin rutas no se hace /load, pero las políticas de certificados deben seguir aplicadas en Caddy.
        if (entities.Count == 0)
            return (policies.Count == 0 || await caddyService.ApplyTlsAsync(policies), 0);

        var routes = entities
            .GroupBy(e => e.Host)
            .Select(g => (host: g.Key, active: g.Where(e => e.IsActive).ToList()))
            .Where(g => g.active.Count > 0)
            .Select(g => MapToCaddyRoute(g.host, g.active))
            .ToList();

        var success = await caddyService.LoadConfig(routes, policies);

        return (success, routes.Count);
    }

    public async Task<string> GetCaddyVersion()
    {
        return await caddyService.GetVersion();
    }

    private async Task<(RouteEntity? Existing, List<RouteEntity> Others, string? Error)> CheckOwnership(string id, string host, string? owner)
    {
        var existing = await repository.GetByIdAsync(id);

        // Regla 2: un upsert sin dueño no puede borrar el dueño de una fila existente.
        if (existing is not null && existing.Owner is not null && owner is null)
            return (existing, [], OwnerRequired);

        // Regla 3: un solo dueño por host (comparación ordinal; null es un valor propio).
        var others = (await repository.GetAllByHostAsync(host)).Where(e => e.Id != id).ToList();
        if (others.Any(e => !string.Equals(e.Owner, owner, StringComparison.Ordinal)))
            return (existing, others, HostOwnedByOther);

        return (existing, others, null);
    }

    private async Task<RouteEntity> SaveRegistration(RouteEntity? existing, RouteEntity values)
    {
        if (existing is null)
        {
            await repository.AddAsync(values);
            await repository.SaveChangesAsync();
            return values;
        }

        CopyValues(values, existing);
        await repository.SaveChangesAsync();
        return existing;
    }

    // Publica las rutas activas del host en Caddy o, si no queda ninguna, elimina la ruta.
    private async Task<bool> SyncHost(string host, List<RouteEntity> activeEntities)
    {
        return activeEntities.Count > 0
            ? await caddyService.CreateRoute(MapToCaddyRoute(host, activeEntities))
            : await caddyService.DeleteRoute(host);
    }

    // Revierte un registro tras un fallo de Caddy: lo borra si era nuevo o restaura sus valores previos.
    private async Task<bool> RevertRegistration(string id, RouteEntity? existing, RouteEntity? previous)
    {
        try
        {
            await RestorePrevious(id, existing, previous);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task RestorePrevious(string id, RouteEntity? existing, RouteEntity? previous)
    {
        if (existing is null || previous is null)
            await repository.DeleteAsync(id);
        else
            CopyValues(previous, existing);

        await repository.SaveChangesAsync();
    }

    private static void CopyValues(RouteEntity source, RouteEntity target)
    {
        target.Host = source.Host;
        target.Port = source.Port;
        target.Target = source.Target;
        target.IsActive = source.IsActive;
        target.Owner = source.Owner;
    }

    private static CaddyRoute MapToCaddyRoute(string host, IEnumerable<RouteEntity> entities)
    {
        var upstreams = entities
            .Select(e => $"{e.Target}:{e.Port}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(dial => new CaddyUpstream { Dial = dial })
            .ToList();

        return new CaddyRoute
        {
            Id = host,
            Match = [new() { Host = [host] }],
            Handle =
            [
                new()
                {
                    Handler = "headers",
                    Response = new CaddyResponse
                    {
                        Set = new Dictionary<string, List<string>>
                        {
                            { "X-Cloud-provider", ["LIN Cloud Platform"] }
                        },
                        Delete = ["Via"],
                        Deferred = true
                    }
                },
                new()
                {
                    Handler = "reverse_proxy",
                    Upstreams = upstreams,
                    // Un fallo de conexión se reintenta (en otro upstream si lo hay) en lugar de devolver 502 al instante.
                    LoadBalancing = new CaddyLoadBalancing { TryDuration = "5s", TryInterval = "250ms" },
                    // Con varios upstreams, el que no acepta conexiones sale unos segundos de la rotación. Con uno solo no
                    // se activa: marcarlo caído dejaría el host sin upstream durante fail_duration.
                    HealthChecks = upstreams.Count > 1 ? new CaddyHealthChecks { Passive = new CaddyPassiveHealthChecks() } : null,
                    Headers = new CaddyHeaders
                    {
                        Request = new CaddyHeaderAction { Delete = ["Via"] },
                        Response = new CaddyHeaderAction
                        {
                            Delete = ["Via"],
                            Set = new Dictionary<string, List<string>>
                            {
                                { "X-Upstream", ["{http.reverse_proxy.upstream.hostport}"] }
                            }
                        }
                    }
                }
            ]
        };
    }
}

using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Results;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Constants;
using LIN.Cloud.Caddy.Services.Services.Caddy;

namespace LIN.Cloud.Caddy.Services.Services.Routes.Implementations;

internal class RouteService(IRouteRepository repository, ICertificatePolicyRepository certificatePolicyRepository, ICaddyService caddyService) : IRouteService
{
    // Prefijo de Id de las rutas de dominios personalizados, que siempre exigen dueño.
    private const string CustomPrefix = "custom_";

    // Guardia de dueño (D17): en las reglas 1-3 no se toca ni la base de datos ni Caddy.
    public async Task<Result<string>> CreateRegistrationAsync(string id, string host, int port, string target, bool isActive = true, string? owner = null)
    {
        // Un dueño vacío o en blanco equivale a no tener dueño.
        var routeOwner = string.IsNullOrWhiteSpace(owner) ? null : owner;

        var ownership = await CheckOwnershipAsync(id, host, routeOwner);
        if (!ownership.IsSuccess)
            return Result<string>.Failure(ownership.Error);

        var (existing, others) = ownership.Value;

        // Copia de los valores previos para poder revertir el upsert si Caddy falla.
        var previous = existing is null ? null : CopyOf(existing);

        var values = new RouteEntity
        {
            Id = id,
            Host = host,
            Port = port,
            Target = target,
            IsActive = isActive,
            Owner = routeOwner
        };

        var saved = await SaveRegistrationAsync(existing, values);
        if (!saved.IsSuccess)
            return Result<string>.Failure(saved.Error);

        // Las otras filas del host ya están leídas; solo falta la que se acaba de guardar.
        if (await SyncHostAsync(host, others.Append(saved.Value!)))
            return Result<string>.Success("Registration completed successfully.");

        // Regla 4: revertir la fila para no dejar huérfanos en la base de datos.
        return Result<string>.Failure(await TryRevertRegistrationAsync(id, existing, previous)
            ? "Caddy update failed; the database registration was rolled back."
            : "Caddy update failed and the database registration could not be rolled back.");
    }

    public async Task<Result<string>> UpdateStateAsync(string id, bool isActive)
    {
        var route = await repository.GetByIdAsync(id);
        if (route is null)
            return Result<string>.Failure("Registration not found.");

        await repository.UpdateStateAsync(id, isActive);
        await repository.SaveChangesAsync();

        var hostRoutes = await repository.GetAllByHostAsync(route.Host);

        return await SyncHostAsync(route.Host, hostRoutes)
            ? Result<string>.Success("State updated successfully.")
            : Result<string>.Failure("State was updated in the database, but the Caddy update failed.");
    }

    // Baja idempotente: primero se republica el host sin la ruta (solo con las activas que quedan) y después se borra la
    // fila. Si Caddy falla, la fila se conserva y Caddy sigue como estaba; si falla el borrado de la fila, se vuelve a
    // publicar el host con la ruta para que base de datos y Caddy no diverjan. Una ruta inexistente cuenta como borrada.
    public async Task<Result<string>> DeleteRegistrationAsync(string id)
    {
        var route = await repository.GetByIdAsync(id);
        if (route is null)
            return Result<string>.Success("Registration not found; nothing to delete.");

        var hostRoutes = (await repository.GetAllByHostAsync(route.Host)).ToList();

        if (!await SyncHostAsync(route.Host, hostRoutes.Where(r => r.Id != id)))
            return Result<string>.Failure("Caddy update failed; the registration was kept.");

        try
        {
            await repository.DeleteAsync(id);
            await repository.SaveChangesAsync();
            return Result<string>.Success("Deleted successfully.");
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            // Caddy ya no publica la ruta pero la fila sigue: se republica el host tal como estaba. Si también falla,
            // RestoreAllAsync lo dejará coherente con la base de datos.
            await SyncHostAsync(route.Host, hostRoutes);
            return Result<string>.Failure($"Database delete failed: {ex.Message}");
        }
    }

    public async Task<Result<int>> RestoreAllAsync()
    {
        var registrations = (await repository.GetAllAsync()).ToList();
        var policies = await certificatePolicyRepository.GetAllAsync();

        // Sin rutas no se hace /load, pero las políticas de certificados deben seguir aplicadas en Caddy.
        if (registrations.Count == 0)
            return ToRestoreResult(policies.Count == 0 || await caddyService.ApplyTlsAsync(policies), 0);

        var caddyRoutes = registrations
            .GroupBy(r => r.Host)
            .Where(g => g.Any(r => r.IsActive))
            .Select(g => MapToCaddyRoute(g.Key, g.Where(r => r.IsActive)))
            .ToList();

        return ToRestoreResult(await caddyService.LoadConfigAsync(caddyRoutes, policies), caddyRoutes.Count);
    }

    // Devuelve la fila existente con ese Id (si la hay) y las demás filas del host.
    private async Task<Result<(RouteEntity? Existing, List<RouteEntity> Others)>> CheckOwnershipAsync(string id, string host, string? owner)
    {
        // Regla 1: las rutas custom_ exigen dueño.
        if (owner is null && id.StartsWith(CustomPrefix, StringComparison.Ordinal))
            return Result<(RouteEntity?, List<RouteEntity>)>.Failure(RouteErrors.OwnerRequired);

        try
        {
            var existing = await repository.GetByIdAsync(id);

            // Regla 2: un upsert sin dueño no puede borrar el dueño de una fila existente.
            if (existing is { Owner: not null } && owner is null)
                return Result<(RouteEntity?, List<RouteEntity>)>.Failure(RouteErrors.OwnerRequired);

            var others = (await repository.GetAllByHostAsync(host)).Where(r => r.Id != id).ToList();

            // Regla 3: un solo dueño por host (comparación ordinal; null es un valor propio).
            return others.Any(r => !string.Equals(r.Owner, owner, StringComparison.Ordinal))
                ? Result<(RouteEntity?, List<RouteEntity>)>.Failure(RouteErrors.HostOwnedByOther)
                : Result<(RouteEntity?, List<RouteEntity>)>.Success((existing, others));
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            return Result<(RouteEntity?, List<RouteEntity>)>.Failure($"Database query failed: {ex.Message}");
        }
    }

    private async Task<Result<RouteEntity>> SaveRegistrationAsync(RouteEntity? existing, RouteEntity values)
    {
        try
        {
            if (existing is null)
                await repository.AddAsync(values);
            else
                CopyValues(values, existing);

            await repository.SaveChangesAsync();
            return Result<RouteEntity>.Success(existing ?? values);
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            return Result<RouteEntity>.Failure($"Database save failed: {ex.Message}");
        }
    }

    // Borra el registro si era nuevo o restaura sus valores previos.
    private async Task<bool> TryRevertRegistrationAsync(string id, RouteEntity? existing, RouteEntity? previous)
    {
        try
        {
            if (existing is null || previous is null)
                await repository.DeleteAsync(id);
            else
                CopyValues(previous, existing);

            await repository.SaveChangesAsync();
            return true;
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            return false;
        }
    }

    // Publica las rutas activas del host en Caddy o, si no queda ninguna, elimina la ruta.
    private async Task<bool> SyncHostAsync(string host, IEnumerable<RouteEntity> hostRoutes)
    {
        var activeRoutes = hostRoutes.Where(r => r.IsActive).ToList();

        return activeRoutes.Count > 0
            ? await caddyService.CreateRouteAsync(MapToCaddyRoute(host, activeRoutes))
            : await caddyService.DeleteRouteAsync(host);
    }

    private static Result<int> ToRestoreResult(bool restored, int count)
    {
        return restored ? Result<int>.Success(count) : Result<int>.Failure("Failed to restore routes to Caddy.");
    }

    private static RouteEntity CopyOf(RouteEntity route)
    {
        var copy = new RouteEntity { Id = route.Id };
        CopyValues(route, copy);
        return copy;
    }

    private static void CopyValues(RouteEntity source, RouteEntity target)
    {
        target.Host = source.Host;
        target.Port = source.Port;
        target.Target = source.Target;
        target.IsActive = source.IsActive;
        target.Owner = source.Owner;
    }

    private static CaddyRoute MapToCaddyRoute(string host, IEnumerable<RouteEntity> routes)
    {
        var upstreams = routes
            .Select(r => $"{r.Target}:{r.Port}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(d => new CaddyUpstream { Dial = d })
            .ToList();

        return new CaddyRoute
        {
            Id = host,
            Match = [new CaddyMatch { Host = [host] }],
            Handle = [BuildHeadersHandle(), BuildProxyHandle(upstreams)]
        };
    }

    private static CaddyHandle BuildHeadersHandle()
    {
        return new CaddyHandle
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
        };
    }

    private static CaddyHandle BuildProxyHandle(List<CaddyUpstream> upstreams)
    {
        return new CaddyHandle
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
        };
    }
}

using LIN.Cloud.Caddy.Persistence.Models;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Interfaces;
using LIN.Cloud.Caddy.Services.Models;

namespace LIN.Cloud.Caddy.Services.Implementations;

internal class RouteService(IRouteRepository repository, ICaddyService caddyService) : IRouteService
{
    /// <summary>
    /// Código de error: el host ya tiene una ruta con otro dueño (o una tiene dueño y la otra no).
    /// </summary>
    public const string HostOwnedByOther = "host_owned_by_other";

    /// <summary>
    /// Código de error: la ruta exige dueño (Id <c>custom_*</c>) o el upsert intentaba borrar un dueño existente.
    /// </summary>
    public const string OwnerRequired = "owner_required";

    /// <summary>
    /// Prefijo de Id de las rutas de dominios personalizados, que siempre exigen dueño.
    /// </summary>
    private const string CustomPrefix = "custom_";

    /// <summary>
    /// Crea (o actualiza por Id) un registro de ruta en la base de datos y lo sincroniza con Caddy.
    /// Aplica la guardia de dueño (D17):
    /// 1. Un Id <c>custom_*</c> sin dueño se rechaza con <see cref="OwnerRequired"/>.
    /// 2. Un upsert sin dueño sobre una fila que lo tiene se rechaza con <see cref="OwnerRequired"/>.
    /// 3. Si otra ruta del mismo host tiene un dueño distinto (null cuenta como valor propio) se rechaza con <see cref="HostOwnedByOther"/>.
    /// 4. Si Caddy falla tras guardar, la fila se revierte (se borra si era nueva o se restauran sus valores).
    /// En los casos 1-3 no se toca ni la base de datos ni Caddy.
    /// </summary>
    /// <param name="id">ID único del registro.</param>
    /// <param name="host">Host o dominio de la ruta.</param>
    /// <param name="port">Puerto del servicio destino.</param>
    /// <param name="target">IP o host del servicio destino.</param>
    /// <param name="isActive">Indica si la ruta debe estar activa.</param>
    /// <param name="owner">Dueño lógico de la ruta (por ejemplo "res:{id}"); null para rutas de plataforma.</param>
    public async Task<(bool success, string message)> CreateRegistration(string id, string host, int port, string target, bool isActive = true, string? owner = null)
    {
        // Un dueño vacío o en blanco equivale a no tener dueño.
        owner = string.IsNullOrWhiteSpace(owner) ? null : owner;

        // Regla 1: las rutas custom_ exigen dueño.
        if (owner is null && id.StartsWith(CustomPrefix, StringComparison.Ordinal))
            return (false, OwnerRequired);

        RouteEntity? existing;
        List<RouteEntity> others;
        try
        {
            existing = await repository.GetByIdAsync(id);

            // Regla 2: un upsert sin dueño no puede borrar el dueño de una fila existente.
            if (existing is not null && existing.Owner is not null && owner is null)
                return (false, OwnerRequired);

            // Regla 3: un solo dueño por host (comparación ordinal; null es un valor propio).
            others = (await repository.GetAllByHostAsync(host)).Where(e => e.Id != id).ToList();
            if (others.Any(e => !string.Equals(e.Owner, owner, StringComparison.Ordinal)))
                return (false, HostOwnedByOther);
        }
        catch (Exception ex)
        {
            return (false, $"Error al consultar la base de datos: {ex.Message}");
        }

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

        RouteEntity saved;
        try
        {
            if (existing != null)
            {
                existing.Host = host;
                existing.Port = port;
                existing.Target = target;
                existing.IsActive = isActive;
                existing.Owner = owner;
                saved = existing;
            }
            else
            {
                saved = new RouteEntity
                {
                    Id = id,
                    Host = host,
                    Port = port,
                    Target = target,
                    IsActive = isActive,
                    Owner = owner
                };
                await repository.AddAsync(saved);
            }

            await repository.SaveChangesAsync();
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
            if (activeEntities.Count > 0)
            {
                var caddyRoute = MapToCaddyRoute(host, activeEntities);
                caddySuccess = await caddyService.CreateRoute(caddyRoute);
            }
            else
            {
                caddySuccess = await caddyService.DeleteRoute(host);
            }
        }
        catch
        {
            caddySuccess = false;
        }

        if (!caddySuccess)
        {
            // Regla 4: revertir la fila para no dejar huérfanos en la base de datos.
            var reverted = await RevertRegistration(id, existing, previous);
            return reverted
                ? (false, "Falló la actualización en Caddy; se revirtió el registro en la base de datos.")
                : (false, "Falló la actualización en Caddy y no se pudo revertir el registro en la base de datos.");
        }

        return (true, "Registro completado con éxito.");
    }

    /// <summary>
    /// Revierte un registro tras un fallo de Caddy: lo borra si era nuevo o restaura sus valores previos.
    /// </summary>
    /// <param name="id">ID del registro.</param>
    /// <param name="existing">Entidad rastreada si el registro ya existía; null si era nuevo.</param>
    /// <param name="previous">Copia de los valores previos (null si era nuevo).</param>
    /// <returns>True si la reversión se guardó.</returns>
    private async Task<bool> RevertRegistration(string id, RouteEntity? existing, RouteEntity? previous)
    {
        try
        {
            if (existing is null || previous is null)
            {
                await repository.DeleteAsync(id);
            }
            else
            {
                existing.Host = previous.Host;
                existing.Port = previous.Port;
                existing.Target = previous.Target;
                existing.IsActive = previous.IsActive;
                existing.Owner = previous.Owner;
            }

            await repository.SaveChangesAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Actualiza el estado activo/inactivo de un registro y sincroniza con Caddy.
    /// </summary>
    /// <param name="id">ID del registro.</param>
    /// <param name="isActive">Nuevo estado.</param>
    public async Task<(bool success, string message)> UpdateState(string id, bool isActive)
    {
        var entity = await repository.GetByIdAsync(id);
        if (entity == null)
            return (false, "Registro no encontrado.");

        var host = entity.Host;

        await repository.UpdateStateAsync(id, isActive);
        await repository.SaveChangesAsync();

        var hostEntities = await repository.GetAllByHostAsync(host);
        var activeEntities = hostEntities.Where(e => e.IsActive).ToList();

        bool caddySuccess;
        if (activeEntities.Count > 0)
        {
            var caddyRoute = MapToCaddyRoute(host, activeEntities);
            caddySuccess = await caddyService.CreateRoute(caddyRoute);
        }
        else
        {
            caddySuccess = await caddyService.DeleteRoute(host);
        }

        if (!caddySuccess)
            return (false, "Se actualizó el estado en la base de datos, pero falló la actualización en Caddy.");

        return (true, "Estado actualizado con éxito.");
    }

    /// <summary>
    /// Elimina un registro de ruta de la base de datos y de Caddy.
    /// </summary>
    /// <param name="id">ID del registro a eliminar.</param>
    public async Task<(bool success, string message)> DeleteRegistration(string id)
    {
        var entity = await repository.GetByIdAsync(id);
        if (entity == null)
            return (false, "Registro no encontrado.");

        var host = entity.Host;

        await repository.DeleteAsync(id);
        await repository.SaveChangesAsync();

        var remaining = (await repository.GetAllByHostAsync(host)).ToList();

        bool caddySuccess;
        if (remaining.Count > 0)
        {
            var caddyRoute = MapToCaddyRoute(host, remaining);
            caddySuccess = await caddyService.CreateRoute(caddyRoute);
        }
        else
        {
            caddySuccess = await caddyService.DeleteRoute(host);
        }

        if (!caddySuccess)
            return (false, "Se eliminó de la base de datos, pero Caddy reportó un error o la ruta no existía en Caddy.");

        return (true, "Eliminación exitosa.");
    }

    public async Task<(bool success, int count)> RestoreAll()
    {
        var entities = await repository.GetAllAsync();
        var routeList = entities.ToList();

        if (routeList.Count == 0)
            return (true, 0);

        var routes = routeList
            .GroupBy(e => e.Host)
            .Select(g => (host: g.Key, active: g.Where(e => e.IsActive).ToList()))
            .Where(g => g.active.Count > 0)
            .Select(g => MapToCaddyRoute(g.host, g.active))
            .ToList();

        var success = await caddyService.LoadConfig(routes);

        return (success, routes.Count);
    }

    /// <summary>
    /// Obtiene la versión de Caddy.
    /// </summary>
    public async Task<string> GetCaddyVersion()
    {
        return await caddyService.GetVersion();
    }

    private static CaddyRoute MapToCaddyRoute(string host, IEnumerable<RouteEntity> entities)
    {
        return new CaddyRoute
        {
            Id = host,
            Match = new List<CaddyMatch> { new() { Host = new List<string> { host } } },
            Handle = new List<CaddyHandle>
            {
                new()
                {
                    Handler = "headers",
                    Response = new CaddyResponse
                    {
                        Set = new Dictionary<string, List<string>>
                        {
                            { "X-Cloud-provider", new List<string> { "LIN Cloud Platform" } }
                        },
                        Delete = new List<string> { "Via" },
                        Deferred = true
                    }
                },
                new()
                {
                    Handler = "reverse_proxy",
                    Upstreams = entities.Select(e => new CaddyUpstream { Dial = $"{e.Target}:{e.Port}" }).ToList(),
                    Headers = new CaddyHeaders
                    {
                        Request = new CaddyHeaderAction { Delete = new List<string> { "Via" } },
                        Response = new CaddyHeaderAction
                        {
                            Delete = new List<string> { "Via" },
                            Set = new Dictionary<string, List<string>>
                            {
                                { "X-Upstream", new List<string> { "{http.reverse_proxy.upstream.hostport}" } }
                            }
                        }
                    }
                }
            }
        };
    }
}
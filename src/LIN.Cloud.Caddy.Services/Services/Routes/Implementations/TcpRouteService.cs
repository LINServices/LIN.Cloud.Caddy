using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Results;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Services.Caddy;

namespace LIN.Cloud.Caddy.Services.Services.Routes.Implementations;

internal class TcpRouteService(ITcpRouteRepository repository, ICaddyService caddyService) : ITcpRouteService
{
    // Puertos usados por Caddy (HTTP/HTTPS/Admin API) que no pueden publicarse como TCP.
    private static readonly int[] ReservedPorts = [80, 443, 2019];

    public async Task<Result<string>> CreateRegistrationAsync(string id, int listenPort, string? host, int port, string target, string protocol, bool terminateTls = false, bool isActive = true, bool managedCertificate = false)
    {
        var values = new TcpRouteEntity
        {
            Id = id,
            ListenPort = listenPort,
            Host = (host ?? string.Empty).Trim().ToLowerInvariant(),
            TerminateTls = terminateTls,
            Port = port,
            Target = target,
            Protocol = protocol,
            IsActive = isActive,
            ManagedCertificate = managedCertificate
        };

        if (FindValidationError(values) is { } validationError)
            return Result<string>.Failure(validationError);

        var saved = await SaveRegistrationAsync(values);
        if (!saved.IsSuccess)
            return Result<string>.Failure(saved.Error);

        var synced = await SyncPortAsync(listenPort);
        if (saved.Value is { } previousPort)
            synced &= await SyncPortAsync(previousPort);

        return synced
            ? Result<string>.Success("TCP registration completed successfully.")
            : Result<string>.Failure("Saved to the database, but the Caddy update failed.");
    }

    public async Task<Result<string>> UpdateStateAsync(string id, bool isActive)
    {
        var route = await repository.GetByIdAsync(id);
        if (route is null)
            return Result<string>.Failure("Registration not found.");

        await repository.UpdateStateAsync(id, isActive);
        await repository.SaveChangesAsync();

        return await SyncPortAsync(route.ListenPort)
            ? Result<string>.Success("State updated successfully.")
            : Result<string>.Failure("State was updated in the database, but the Caddy update failed.");
    }

    public async Task<Result<string>> DeleteRegistrationAsync(string id)
    {
        var route = await repository.GetByIdAsync(id);
        if (route is null)
            return Result<string>.Failure("Registration not found.");

        await repository.DeleteAsync(id);
        await repository.SaveChangesAsync();

        return await SyncPortAsync(route.ListenPort)
            ? Result<string>.Success("Deleted successfully.")
            : Result<string>.Failure("Deleted from the database, but Caddy reported an error.");
    }

    public async Task<List<TcpRouteEntity>> GetAllAsync()
    {
        return [.. await repository.GetAllAsync()];
    }

    public async Task<Result<int>> RestoreAllAsync()
    {
        var activeRoutes = (await repository.GetAllAsync()).Where(r => r.IsActive).ToList();

        var servers = activeRoutes
            .GroupBy(r => r.ListenPort)
            .ToDictionary(g => ServerName(g.Key), g => MapToCaddyServer(g.Key, g));

        // Los servers se restauran aunque falle la emisión de certificados.
        var certificatesEnsured = await caddyService.EnsureCertificateHostsAsync(TlsHosts(activeRoutes));
        var serversReplaced = await caddyService.ReplaceTcpServersAsync(servers);

        return certificatesEnsured && serversReplaced
            ? Result<int>.Success(servers.Count)
            : Result<int>.Failure("Failed to restore TCP servers to Caddy.");
    }

    // Falla si otro registro ya usa el puerto con el mismo host. Si el registro cambió de puerto,
    // devuelve el puerto anterior para sincronizarlo también.
    private async Task<Result<int?>> SaveRegistrationAsync(TcpRouteEntity values)
    {
        try
        {
            var conflict = (await repository.GetAllByListenPortAsync(values.ListenPort))
                .FirstOrDefault(r => r.Host == values.Host && r.Id != values.Id);

            return conflict is null
                ? Result<int?>.Success(await UpsertAsync(values))
                : Result<int?>.Failure(PortInUseMessage(conflict));
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            return Result<int?>.Failure($"Database save failed: {ex.Message}");
        }
    }

    // Devuelve el puerto anterior si el registro ya existía en otro puerto.
    private async Task<int?> UpsertAsync(TcpRouteEntity values)
    {
        var existing = await repository.GetByIdAsync(values.Id);
        var previousPort = existing?.ListenPort;

        if (existing is null)
            await repository.AddAsync(values);
        else
            CopyValues(values, existing);

        await repository.SaveChangesAsync();
        return previousPort == values.ListenPort ? null : previousPort;
    }

    // Sincroniza con Caddy el server de un puerto a partir de sus registros activos:
    // una ruta por host (SNI) y, si hay un registro sin host, una ruta por defecto al final.
    private async Task<bool> SyncPortAsync(int listenPort)
    {
        var activeRoutes = (await repository.GetAllByListenPortAsync(listenPort)).Where(r => r.IsActive).ToList();

        // El certificado debe existir antes de que Caddy acepte conexiones TLS para el host.
        if (!await caddyService.EnsureCertificateHostsAsync(TlsHosts(activeRoutes)))
            return false;

        return activeRoutes.Count > 0
            ? await caddyService.UpsertTcpServerAsync(ServerName(listenPort), MapToCaddyServer(listenPort, activeRoutes))
            : await caddyService.DeleteTcpServerAsync(ServerName(listenPort));
    }

    private static string? FindValidationError(TcpRouteEntity route)
    {
        return route switch
        {
            { ListenPort: < 1 or > 65535 } or { Port: < 1 or > 65535 } => "Ports must be between 1 and 65535.",
            _ when ReservedPorts.Contains(route.ListenPort) => $"Port {route.ListenPort} is reserved by Caddy.",
            { TerminateTls: true, Host: "" } => "TerminateTls requires a host to issue the certificate.",
            { TerminateTls: true } when route.Host.Contains('*') => "The host cannot contain wildcards.",
            _ => null
        };
    }

    private static string PortInUseMessage(TcpRouteEntity conflict)
    {
        var scope = conflict.Host.Length == 0 ? "without a host" : $"for host '{conflict.Host}'";
        return $"Port {conflict.ListenPort} is already in use {scope} by registration '{conflict.Id}'.";
    }

    private static void CopyValues(TcpRouteEntity source, TcpRouteEntity target)
    {
        target.ListenPort = source.ListenPort;
        target.Host = source.Host;
        target.TerminateTls = source.TerminateTls;
        target.Port = source.Port;
        target.Target = source.Target;
        target.Protocol = source.Protocol;
        target.IsActive = source.IsActive;
        target.ManagedCertificate = source.ManagedCertificate;
    }

    // MySQL no termina TLS en Caddy: el módulo caddy-l4-mysql enruta por SNI y deja el TLS de extremo a extremo,
    // así que no hay certificado que emitir aunque el registro llegue con TerminateTls.
    private static bool IsMySql(TcpRouteEntity route)
    {
        return string.Equals(route.Protocol, "mysql", StringComparison.OrdinalIgnoreCase);
    }

    // Las rutas con ManagedCertificate tienen su propia política (api/Certificates): su host nunca entra en la política 0 (D13).
    private static IEnumerable<string> TlsHosts(IEnumerable<TcpRouteEntity> routes)
    {
        return routes.Where(r => r.TerminateTls && !r.ManagedCertificate && !IsMySql(r)).Select(r => r.Host);
    }

    private static string ServerName(int listenPort)
    {
        return $"tcp-{listenPort}";
    }

    private static CaddyTcpServer MapToCaddyServer(int listenPort, IEnumerable<TcpRouteEntity> routes)
    {
        // Las rutas con host van primero; la ruta sin host (cualquier conexión) actúa como fallback.
        var caddyRoutes = routes
            .OrderBy(r => r.Host.Length == 0)
            .Select(MapToCaddyRoute)
            .ToList();

        // En MySQL el servidor habla primero: antes de leer el SNI hay que saludar y recibir el SSLRequest.
        // mysql_greet va primero y sin matcher; las rutas siguientes ya ven el ClientHello.
        if (routes.Any(IsMySql))
            caddyRoutes.Insert(0, new CaddyTcpRoute { Handle = [new CaddyTcpHandle { Handler = "mysql_greet" }] });

        return new CaddyTcpServer
        {
            Listen = [$":{listenPort}"],
            Routes = caddyRoutes
        };
    }

    private static CaddyTcpRoute MapToCaddyRoute(TcpRouteEntity route)
    {
        return new CaddyTcpRoute
        {
            Match = route.Host.Length == 0 ? null : [new CaddyTcpMatch { Tls = new CaddyTcpTlsMatch { Sni = [route.Host] } }],
            Handle = BuildHandlers(route)
        };
    }

    private static List<CaddyTcpHandle> BuildHandlers(TcpRouteEntity route)
    {
        var dial = $"{route.Target}:{route.Port}";

        // PROXY protocol v2: el destino (imágenes linplatform) ve la IP real del cliente y no la de Caddy.
        if (IsMySql(route))
            return [new CaddyTcpHandle { Handler = "mysql_proxy", Dial = dial, ProxyProtocol = "v2" }];

        var proxy = new CaddyTcpHandle { Upstreams = [new CaddyTcpUpstream { Dial = [dial] }], ProxyProtocol = "v2" };

        // Terminación TLS: Caddy hace el handshake y el destino recibe tráfico en claro.
        return route.TerminateTls ? [BuildTlsHandler(route), proxy] : [proxy];
    }

    private static CaddyTcpHandle BuildTlsHandler(TcpRouteEntity route)
    {
        return new CaddyTcpHandle
        {
            Handler = "tls",
            ConnectionPolicies = route.Protocol.ToLowerInvariant() switch
            {
                // sslnegotiation=direct (PostgreSQL 17, Npgsql) exige ALPN "postgresql"; sin él el handshake aborta.
                "postgres" => [new CaddyTcpConnectionPolicy { Alpn = ["postgresql"] }],
                // SQL Server con Encrypt=Strict (TDS 8.0) exige ALPN "tds/8.0"; sin él el cliente recibe la alerta TLS 120.
                "sqlserver" => [new CaddyTcpConnectionPolicy { Alpn = ["tds/8.0"] }],
                _ => null
            }
        };
    }
}

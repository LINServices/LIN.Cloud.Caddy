using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos.Caddy;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

internal class TcpRouteService(ITcpRouteRepository repository, ICaddyService caddyService) : ITcpRouteService
{
    // Puertos usados por Caddy (HTTP/HTTPS/Admin API) que no pueden publicarse como TCP.
    private static readonly int[] ReservedPorts = [80, 443, 2019];

    public async Task<(bool success, string message)> CreateRegistration(string id, int listenPort, string host, int port, string target, string protocol, bool terminateTls = false, bool isActive = true, bool managedCertificate = false)
    {
        if (listenPort is < 1 or > 65535 || port is < 1 or > 65535)
            return (false, "Los puertos deben estar entre 1 y 65535.");

        if (ReservedPorts.Contains(listenPort))
            return (false, $"El puerto {listenPort} está reservado por Caddy.");

        host = (host ?? string.Empty).Trim().ToLowerInvariant();

        if (terminateTls && host.Length == 0)
            return (false, "TerminateTls requiere un host para emitir el certificado.");

        if (terminateTls && host.Contains('*'))
            return (false, "El host no puede contener comodines.");

        var values = new TcpRouteEntity
        {
            Id = id,
            ListenPort = listenPort,
            Host = host,
            TerminateTls = terminateTls,
            Port = port,
            Target = target,
            Protocol = protocol,
            IsActive = isActive,
            ManagedCertificate = managedCertificate
        };

        string? conflict;
        int? previousPort;
        try
        {
            (conflict, previousPort) = await SaveRegistration(values);
        }
        catch (Exception ex)
        {
            return (false, $"Error al guardar en la base de datos: {ex.Message}");
        }

        if (conflict is not null)
            return (false, conflict);

        var caddySuccess = await SyncPort(listenPort);
        if (previousPort is not null)
            caddySuccess &= await SyncPort(previousPort.Value);

        if (!caddySuccess)
            return (false, "Se guardó en la base de datos pero falló la actualización en Caddy.");

        return (true, "Registro TCP completado con éxito.");
    }

    public async Task<(bool success, string message)> UpdateState(string id, bool isActive)
    {
        var entity = await repository.GetByIdAsync(id);
        if (entity is null)
            return (false, "Registro no encontrado.");

        var listenPort = entity.ListenPort;

        await repository.UpdateStateAsync(id, isActive);
        await repository.SaveChangesAsync();

        if (!await SyncPort(listenPort))
            return (false, "Se actualizó el estado en la base de datos, pero falló la actualización en Caddy.");

        return (true, "Estado actualizado con éxito.");
    }

    public async Task<(bool success, string message)> DeleteRegistration(string id)
    {
        var entity = await repository.GetByIdAsync(id);
        if (entity is null)
            return (false, "Registro no encontrado.");

        var listenPort = entity.ListenPort;

        await repository.DeleteAsync(id);
        await repository.SaveChangesAsync();

        if (!await SyncPort(listenPort))
            return (false, "Se eliminó de la base de datos, pero Caddy reportó un error.");

        return (true, "Eliminación exitosa.");
    }

    public async Task<List<TcpRouteEntity>> GetAll()
    {
        return [.. await repository.GetAllAsync()];
    }

    public async Task<(bool success, int count)> RestoreAll()
    {
        var active = (await repository.GetAllAsync())
            .Where(e => e.IsActive)
            .ToList();

        var servers = active
            .GroupBy(e => e.ListenPort)
            .ToDictionary(g => ServerName(g.Key), g => MapToCaddyServer(g.Key, g));

        var certs = await caddyService.EnsureCertificateHosts(TlsHosts(active));
        var success = await caddyService.ReplaceTcpServers(servers);

        return (success && certs, servers.Count);
    }

    // Devuelve el mensaje de conflicto si otro registro ya usa el puerto con el mismo host y,
    // si el registro cambió de puerto, el puerto anterior para sincronizarlo también.
    private async Task<(string? Conflict, int? PreviousPort)> SaveRegistration(TcpRouteEntity values)
    {
        var sameHost = (await repository.GetAllByListenPortAsync(values.ListenPort))
            .FirstOrDefault(e => e.Host == values.Host && e.Id != values.Id);
        if (sameHost is not null)
            return (PortInUseMessage(values.ListenPort, values.Host, sameHost.Id), null);

        var existing = await repository.GetByIdAsync(values.Id);
        int? previousPort = existing is not null && existing.ListenPort != values.ListenPort ? existing.ListenPort : null;

        if (existing is null)
            await repository.AddAsync(values);
        else
            CopyValues(values, existing);

        await repository.SaveChangesAsync();
        return (null, previousPort);
    }

    // Sincroniza con Caddy el server de un puerto a partir de sus registros activos:
    // una ruta por host (SNI) y, si hay un registro sin host, una ruta por defecto al final.
    private async Task<bool> SyncPort(int listenPort)
    {
        var active = (await repository.GetAllByListenPortAsync(listenPort))
            .Where(e => e.IsActive)
            .ToList();

        var name = ServerName(listenPort);

        // El certificado debe existir antes de que Caddy acepte conexiones TLS para el host.
        if (!await caddyService.EnsureCertificateHosts(TlsHosts(active)))
            return false;

        return active.Count > 0
            ? await caddyService.UpsertTcpServer(name, MapToCaddyServer(listenPort, active))
            : await caddyService.DeleteTcpServer(name);
    }

    private static string PortInUseMessage(int listenPort, string host, string registrationId)
    {
        var scope = host.Length == 0 ? "sin host" : $"el host '{host}'";
        return $"El puerto {listenPort} ya está en uso {scope} por el registro '{registrationId}'.";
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
    private static bool IsMySql(TcpRouteEntity e)
    {
        return string.Equals(e.Protocol, "mysql", StringComparison.OrdinalIgnoreCase);
    }

    // Las rutas con ManagedCertificate tienen su propia política (api/Certificates): su host nunca entra en la política 0 (D13).
    private static IEnumerable<string> TlsHosts(IEnumerable<TcpRouteEntity> entities)
    {
        return entities.Where(e => e.TerminateTls && !e.ManagedCertificate && !IsMySql(e)).Select(e => e.Host);
    }

    private static string ServerName(int listenPort)
    {
        return $"tcp-{listenPort}";
    }

    private static List<CaddyTcpHandle> BuildHandlers(TcpRouteEntity e)
    {
        if (IsMySql(e))
            return [new CaddyTcpHandle { Handler = "mysql_proxy", Dial = $"{e.Target}:{e.Port}", ProxyProtocol = "v2" }];

        List<CaddyTcpHandle> handlers = [];

        // Terminación TLS: Caddy hace el handshake y el destino recibe tráfico en claro.
        if (e.TerminateTls)
            handlers.Add(BuildTlsHandler(e));

        handlers.Add(new CaddyTcpHandle
        {
            Upstreams = [new CaddyTcpUpstream { Dial = [$"{e.Target}:{e.Port}"] }],
            // PROXY protocol v2: el destino (imágenes linplatform) ve la IP real del cliente y no la de Caddy.
            ProxyProtocol = "v2"
        });

        return handlers;
    }

    private static CaddyTcpHandle BuildTlsHandler(TcpRouteEntity e)
    {
        var tls = new CaddyTcpHandle { Handler = "tls" };

        // sslnegotiation=direct (PostgreSQL 17, Npgsql) exige ALPN "postgresql"; sin él el handshake aborta.
        if (string.Equals(e.Protocol, "postgres", StringComparison.OrdinalIgnoreCase))
            tls.ConnectionPolicies = [new CaddyTcpConnectionPolicy { Alpn = ["postgresql"] }];

        // SQL Server con Encrypt=Strict (TDS 8.0) exige ALPN "tds/8.0"; sin él el cliente recibe la alerta TLS 120.
        else if (string.Equals(e.Protocol, "sqlserver", StringComparison.OrdinalIgnoreCase))
            tls.ConnectionPolicies = [new CaddyTcpConnectionPolicy { Alpn = ["tds/8.0"] }];

        return tls;
    }

    private static CaddyTcpServer MapToCaddyServer(int listenPort, IEnumerable<TcpRouteEntity> entities)
    {
        // Las rutas con host van primero; la ruta sin host (cualquier conexión) actúa como fallback.
        var routes = entities
            .OrderBy(e => e.Host.Length == 0)
            .Select(e => new CaddyTcpRoute
            {
                Match = e.Host.Length == 0
                    ? null
                    : [new CaddyTcpMatch { Tls = new CaddyTcpTlsMatch { Sni = [e.Host] } }],
                Handle = BuildHandlers(e)
            })
            .ToList();

        // En MySQL el servidor habla primero: antes de leer el SNI hay que saludar y recibir el SSLRequest.
        // mysql_greet va primero y sin matcher; las rutas siguientes ya ven el ClientHello.
        if (entities.Any(IsMySql))
            routes.Insert(0, new CaddyTcpRoute { Handle = [new CaddyTcpHandle { Handler = "mysql_greet" }] });

        return new CaddyTcpServer
        {
            Listen = [$":{listenPort}"],
            Routes = routes
        };
    }
}

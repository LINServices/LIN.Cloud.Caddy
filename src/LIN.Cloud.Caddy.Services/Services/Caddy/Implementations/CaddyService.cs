using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Services.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LIN.Cloud.Caddy.Services.Services.Caddy.Implementations;

internal class CaddyService(HttpClient httpClient, IConfiguration configuration, ILogger<CaddyService>? logger = null) : ICaddyService
{
    // Nombre del logger de accesos: Caddy lo publica como "http.log.access.<nombre>".
    private const string AccessLoggerName = "access";

    // Serializa las modificaciones de la configuración de Caddy: solo una a la vez.
    private static readonly SemaphoreSlim RoutesSemaphore = new(1, 1);
    private static readonly object AccessLogs = new { default_logger_name = AccessLoggerName };
    private static readonly object Admin = new { listen = "0.0.0.0:2019" };
    private static readonly string[] HttpListen = [":80", ":443"];

    private readonly string _caddyAdminBaseUrl = configuration["Caddy:AdminBaseUrl"] ?? "http://127.0.0.1:2019";
    private readonly string _accessLogPath = configuration["Telemetry:AccessLogPath"] ?? "/var/log/caddy/access.log";

    // Token de la API de Cloudflare para los retos DNS-01, leído desde la configuración (appsettings).
    private readonly string _cloudflareApiToken = string.IsNullOrWhiteSpace(configuration["Cloudflare:ApiToken"]) ? CaddyTlsAppBuilder.DefaultCloudflareApiToken : configuration["Cloudflare:ApiToken"]!.Trim();

    // CA ACME de las políticas adicionales (p. ej. staging de Let's Encrypt); vacío = CA por defecto de Caddy.
    private readonly string? _acmeCa = string.IsNullOrWhiteSpace(configuration["Tls:AcmeCa"]) ? null : configuration["Tls:AcmeCa"]!.Trim();

    private string LoggingUrl => $"{_caddyAdminBaseUrl}/config/logging";

    private string HttpServerUrl => $"{_caddyAdminBaseUrl}/config/apps/http/servers/srv0";

    private string RoutesUrl => $"{HttpServerUrl}/routes";

    private string TcpAppUrl => $"{_caddyAdminBaseUrl}/config/apps/layer4";

    private string TlsAppUrl => $"{_caddyAdminBaseUrl}/config/apps/tls";

    public async Task<bool> CreateRouteAsync(CaddyRoute route)
    {
        return await WithRoutesLockAsync(() => UpsertRouteAsync(route));
    }

    public async Task<bool> DeleteRouteAsync(string host)
    {
        return await WithRoutesLockAsync(() => RemoveRouteAsync(host));
    }

    public async Task<bool> LoadConfigAsync(List<CaddyRoute> routes, IReadOnlyList<CertificatePolicyEntity> policies)
    {
        return await WithRoutesLockAsync(() => LoadFullConfigAsync(routes, policies));
    }

    // Es idempotente; sirve para nodos sin rutas, donde no se hace /load al arrancar.
    public async Task<bool> EnsureAccessLoggingAsync()
    {
        return await WithRoutesLockAsync(ConfigureAccessLoggingAsync);
    }

    public async Task<bool> UpsertTcpServerAsync(string name, CaddyTcpServer server)
    {
        return await WithRoutesLockAsync(() => SetTcpServerAsync(name, server));
    }

    public async Task<bool> DeleteTcpServerAsync(string name)
    {
        return await WithRoutesLockAsync(() => RemoveTcpServerAsync(name));
    }

    public async Task<bool> ReplaceTcpServersAsync(Dictionary<string, CaddyTcpServer> servers)
    {
        return await WithRoutesLockAsync(() => SetConfigAsync(TcpAppUrl, new { servers }));
    }

    public async Task<bool> EnsureCertificateHostsAsync(IEnumerable<string> hosts)
    {
        var requiredHosts = hosts
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();

        if (requiredHosts.Count == 0)
            return true;

        return await WithRoutesLockAsync(() => AddCertificateHostsAsync(requiredHosts));
    }

    public async Task<bool> ApplyTlsAsync(IReadOnlyList<CertificatePolicyEntity> policies)
    {
        return await WithRoutesLockAsync(() => ReplaceTlsAppAsync(policies));
    }

    public async Task<string> GetVersionAsync()
    {
        try
        {
            var response = await httpClient.GetAsync($"{_caddyAdminBaseUrl}/version");
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : "Unknown (Caddy Not Responding)";
        }
        catch (Exception ex) when (ex.IsCaddyFailure())
        {
            return "Unknown (Network Error)";
        }
    }

    private async Task<bool> WithRoutesLockAsync(Func<Task<bool>> action, [CallerMemberName] string operation = "")
    {
        await RoutesSemaphore.WaitAsync();
        try
        {
            return await action();
        }
        catch (Exception ex) when (ex.IsCaddyFailure())
        {
            logger?.LogError(ex, "Caddy operation {Operation} failed", operation);
            return false;
        }
        finally
        {
            RoutesSemaphore.Release();
        }
    }

    private async Task<bool> UpsertRouteAsync(CaddyRoute route)
    {
        var current = await httpClient.GetAsync(RoutesUrl);
        var routes = current.IsSuccessStatusCode ? await current.Content.ReadFromJsonAsync<List<CaddyRoute>>() : null;

        // Sin srv0 o sin rutas (Caddy responde 200 con "null"): se crea el server completo.
        if (routes is null)
            return await CreateFirstRouteAsync(route);

        var hosts = route.Match.SelectMany(m => m.Host).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!TryReplaceRoute(routes, route, hosts))
            routes.Add(route);

        var patch = await httpClient.PatchAsJsonAsync(RoutesUrl, routes);
        return patch.IsSuccessStatusCode;
    }

    private async Task<bool> CreateFirstRouteAsync(CaddyRoute route)
    {
        await InitializeInfrastructureAsync();

        var response = await httpClient.PostAsJsonAsync(RoutesUrl, route);
        return response.IsSuccessStatusCode;
    }

    private async Task InitializeInfrastructureAsync()
    {
        try
        {
            await CreateBaseServerAsync();
        }
        catch (Exception ex) when (ex.IsCaddyFailure())
        {
            logger?.LogError(ex, "Caddy initialization failed");
        }
    }

    private async Task CreateBaseServerAsync()
    {
        await httpClient.PutAsJsonAsync($"{_caddyAdminBaseUrl}/config/apps", new { });
        await httpClient.PutAsJsonAsync($"{_caddyAdminBaseUrl}/config/apps/http", new { servers = new { } });
        await SetConfigAsync(HttpServerUrl, new { listen = HttpListen, routes = Array.Empty<object>(), logs = AccessLogs });

        if (!await SetConfigAsync(LoggingUrl, BuildLogging()))
            logger?.LogError("Could not configure access logging in Caddy");
    }

    private async Task<bool> RemoveRouteAsync(string host)
    {
        var current = await httpClient.GetAsync(RoutesUrl);
        if (!current.IsSuccessStatusCode)
            return false;

        var routes = await current.Content.ReadFromJsonAsync<List<CaddyRoute>>() ?? [];
        RemoveRoute(routes, host);

        var patch = await httpClient.PatchAsJsonAsync(RoutesUrl, routes);
        return patch.IsSuccessStatusCode;
    }

    private async Task<bool> LoadFullConfigAsync(List<CaddyRoute> routes, IReadOnlyList<CertificatePolicyEntity> policies)
    {
        // /load reemplaza toda la configuración: se conserva el app layer4 (TCP) vigente.
        var layer4 = await GetLayer4ConfigAsync();

        // Sin app tls legible se parte solo de la base: la política 0 se reconstruye igualmente.
        var tls = BuildTlsApp(await GetPlatformHostsAsync() ?? [], policies);

        var response = await PostLoadAsync(new { admin = Admin, logging = BuildLogging(), apps = BuildApps(layer4, routes, tls, true) });
        if (response.IsSuccessStatusCode)
            return true;

        // Si Caddy rechaza el logging (p. ej. no puede crear el archivo de accesos), las rutas se cargan
        // igual sin telemetría (y sin access log, para no volcar cada solicitud al journal):
        // la disponibilidad de los sitios tiene prioridad.
        logger?.LogError("Caddy rejected the configuration with access logging ({Status}): {Body}. Loading without telemetry: requests will NOT be recorded until this is fixed and the API is restarted", (int)response.StatusCode, await response.Content.ReadAsStringAsync());

        var fallback = await PostLoadAsync(new { admin = Admin, apps = BuildApps(layer4, routes, tls, false) });
        if (!fallback.IsSuccessStatusCode)
            logger?.LogError("Caddy rejected the configuration ({Status}): {Body}", (int)fallback.StatusCode, await fallback.Content.ReadAsStringAsync());

        return fallback.IsSuccessStatusCode;
    }

    private async Task<HttpResponseMessage> PostLoadAsync(object config)
    {
        return await httpClient.PostAsJsonAsync($"{_caddyAdminBaseUrl}/load", config);
    }

    private async Task<JsonNode> GetLayer4ConfigAsync()
    {
        return await TryGetLayer4NodeAsync() as JsonObject ?? new JsonObject { ["servers"] = new JsonObject() };
    }

    private async Task<JsonNode?> TryGetLayer4NodeAsync()
    {
        try
        {
            var response = await httpClient.GetAsync(TcpAppUrl);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JsonNode>() : null;
        }
        catch (Exception ex) when (ex.IsCaddyFailure())
        {
            // Sin layer4 vigente (o Caddy sin el módulo): se parte de un app vacío.
            return null;
        }
    }

    private async Task<bool> ConfigureAccessLoggingAsync()
    {
        if (!await SetConfigAsync(LoggingUrl, BuildLogging()))
        {
            logger?.LogError("Could not configure access logging in Caddy; check the permissions of {Path}", _accessLogPath);
            return false;
        }

        // Si srv0 no existe, no se crea aquí (un PUT dejaría un server sin listen ni routes):
        // CreateRouteAsync lo crea completo, con el logging de accesos, al agregar la primera ruta.
        var server = await httpClient.GetAsync(HttpServerUrl);
        if (!server.IsSuccessStatusCode || (await server.Content.ReadAsStringAsync()).Trim() is "" or "null")
        {
            logger?.LogInformation("Caddy does not have srv0 yet: access logging will be enabled when the first route is created");
            return true;
        }

        var isEnabled = await SetConfigAsync($"{HttpServerUrl}/logs", AccessLogs);
        if (!isEnabled)
            logger?.LogError("Could not enable access logging in srv0");

        return isEnabled;
    }

    private async Task<bool> SetTcpServerAsync(string name, CaddyTcpServer server)
    {
        if (await SetConfigAsync(BuildTcpServerUrl(name), server))
            return true;

        // Si el app layer4 aún no existe, se crea junto con el server.
        return await SetConfigAsync(TcpAppUrl, new { servers = new Dictionary<string, CaddyTcpServer> { [name] = server } });
    }

    private async Task<bool> RemoveTcpServerAsync(string name)
    {
        var url = BuildTcpServerUrl(name);
        var response = await httpClient.DeleteAsync(url);
        if (response.IsSuccessStatusCode)
            return true;

        // Caddy responde error cuando la ruta no existe; se confirma consultándola.
        var check = await httpClient.GetAsync(url);
        return check.StatusCode == HttpStatusCode.NotFound || (check.IsSuccessStatusCode && (await check.Content.ReadAsStringAsync()).Trim() == "null");
    }

    private async Task<bool> AddCertificateHostsAsync(List<string> requiredHosts)
    {
        var current = await GetTlsHostsAsync();

        // Sin app tls (Caddy sin LoadConfigAsync previo): se crea con la base y los hosts pedidos.
        if (current is null)
            return await SetConfigAsync(TlsAppUrl, BuildTlsApp(requiredHosts, []));

        // En serie y hasta el primer fallo: AllAsync no evalúa los hosts restantes.
        return await requiredHosts
            .Where(h => !CaddyTlsAppBuilder.IsCovered(h, current))
            .ToAsyncEnumerable()
            .AllAsync(async (h, _) => await AddCertificateHostAsync(h));
    }

    private async Task<bool> AddCertificateHostAsync(string host)
    {
        var certificate = await httpClient.PostAsJsonAsync($"{TlsAppUrl}/certificates/automate", host);
        if (!certificate.IsSuccessStatusCode)
            return false;

        var subject = await httpClient.PostAsJsonAsync($"{TlsAppUrl}/automation/policies/0/subjects", host);
        return subject.IsSuccessStatusCode;
    }

    // Hosts con certificado automático en Caddy, o null si el app tls no existe.
    private async Task<List<string>?> GetTlsHostsAsync()
    {
        try
        {
            var response = await httpClient.GetAsync($"{TlsAppUrl}/certificates/automate");
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<List<string>>() : null;
        }
        catch (Exception ex) when (ex.IsCaddyFailure())
        {
            return null;
        }
    }

    private async Task<bool> ReplaceTlsAppAsync(IReadOnlyList<CertificatePolicyEntity> policies)
    {
        var platformHosts = await GetPlatformHostsAsync();
        if (platformHosts is null)
        {
            logger?.LogError("Could not read the platform hosts from Caddy; the certificate policies are not applied");
            return false;
        }

        var tls = BuildTlsApp(platformHosts, policies);
        var patch = await httpClient.PatchAsJsonAsync(TlsAppUrl, tls);
        if (patch.IsSuccessStatusCode)
            return true;

        // PATCH falla si la app tls aún no existe; PUT la crea.
        var put = await httpClient.PutAsJsonAsync(TlsAppUrl, tls);
        if (put.IsSuccessStatusCode)
            return true;

        logger?.LogError("Caddy rejected the tls app with {Count} additional policies ({Status}): {Body}", policies.Count, (int)patch.StatusCode, await patch.Content.ReadAsStringAsync());
        return false;
    }

    // Hosts de plataforma (subjects de la política 0) en la config viva: [] si Caddy aún no tiene app tls,
    // null si no se pudo leer. Los subjects de las políticas adicionales nunca están en la política 0.
    private async Task<List<string>?> GetPlatformHostsAsync()
    {
        var response = await httpClient.GetAsync(TlsAppUrl);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            return [];

        if (!response.IsSuccessStatusCode)
            return null;

        var body = await response.Content.ReadAsStringAsync();
        return body.Trim() is "" or "null" ? [] : ParsePlatformHosts(body);
    }

    private List<string>? ParsePlatformHosts(string tlsJson)
    {
        try
        {
            return CaddyTlsAppBuilder.ReadPlatformHosts(JsonNode.Parse(tlsJson));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            logger?.LogError(ex, "The Caddy tls app does not have the expected format");
            return null;
        }
    }

    // PATCH reemplaza una ruta existente de la Admin API; si no existe, PUT la crea (PUT sobre una ruta existente responde 409).
    private async Task<bool> SetConfigAsync(string url, object value)
    {
        var patch = await httpClient.PatchAsJsonAsync(url, value);
        if (patch.IsSuccessStatusCode)
            return true;

        var put = await httpClient.PutAsJsonAsync(url, value);
        return put.IsSuccessStatusCode;
    }

    private string BuildTcpServerUrl(string name)
    {
        return $"{TcpAppUrl}/servers/{Uri.EscapeDataString(name)}";
    }

    private JsonObject BuildTlsApp(IEnumerable<string> hosts, IReadOnlyList<CertificatePolicyEntity> policies)
    {
        return CaddyTlsAppBuilder.Build(CaddyTlsAppBuilder.WithBaseHosts(hosts), policies, _acmeCa, _cloudflareApiToken);
    }

    // Logs de acceso en JSON a un archivo local con rotación (sin comprimir). El archivo es el búfer durable:
    // un agente (Vector) lo lee con checkpoint y lo envía a /api/telemetry/ingest, reintentando
    // mientras la API no esté disponible.
    private object BuildLogging()
    {
        string[] accessLogs = [$"http.log.access.{AccessLoggerName}"];

        return new
        {
            logs = new Dictionary<string, object>
            {
                // El log por defecto (stderr) no repite los accesos.
                ["default"] = new { exclude = accessLogs },
                [AccessLoggerName] = new
                {
                    writer = BuildAccessLogWriter(),
                    encoder = new { format = "json" },
                    include = accessLogs
                }
            }
        };
    }

    // Sin compresión: el agente (Vector) solo lee *.log, y un archivo rotado debe seguir legible
    // por si la API o el agente estuvieron caídos al rotar.
    private object BuildAccessLogWriter()
    {
        return new
        {
            output = "file",
            filename = _accessLogPath,
            roll_size_mb = 100,
            roll_gzip = false,
            roll_keep = 20,
            roll_keep_days = 30
        };
    }

    // Busca recursivamente (routes y subroutes de cada handle) la ruta que coincide con los hosts
    // y la reemplaza en su lugar. Devuelve true si se realizó el reemplazo.
    private static bool TryReplaceRoute(List<CaddyRoute> routes, CaddyRoute replacement, HashSet<string> hosts)
    {
        return Enumerable.Range(0, routes.Count).Any(i => TryReplaceAt(routes, i, replacement, hosts));
    }

    private static bool TryReplaceAt(List<CaddyRoute> routes, int index, CaddyRoute replacement, HashSet<string> hosts)
    {
        if (routes[index].Match.Any(m => m.Host.Any(hosts.Contains)))
        {
            routes[index] = replacement;
            return true;
        }

        return routes[index].Handle.Any(h => h.Routes is not null && TryReplaceRoute(h.Routes, replacement, hosts));
    }

    // Elimina, empezando por el final, la primera ruta que coincide con el host; también busca en las subrutas de las que recorre.
    private static void RemoveRoute(List<CaddyRoute> routes, string host)
    {
        var index = routes.Count - 1;
        while (index >= 0 && !TryRemoveAt(routes, index, host))
            index--;
    }

    private static bool TryRemoveAt(List<CaddyRoute> routes, int index, string host)
    {
        if (routes[index].Match.Any(m => m.Host.Any(h => h.Equals(host, StringComparison.OrdinalIgnoreCase))))
        {
            routes.RemoveAt(index);
            return true;
        }

        foreach (var subroutes in routes[index].Handle.Select(h => h.Routes).OfType<List<CaddyRoute>>())
            RemoveRoute(subroutes, host);

        return false;
    }

    private static object BuildApps(JsonNode layer4, List<CaddyRoute> routes, JsonObject tls, bool withAccessLogs)
    {
        object srv0 = withAccessLogs
            ? new { listen = HttpListen, routes, logs = AccessLogs }
            : new { listen = HttpListen, routes };

        return new { layer4, http = new { servers = new { srv0 } }, tls };
    }
}

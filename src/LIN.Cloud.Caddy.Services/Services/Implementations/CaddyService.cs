using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Enumerations;
using LIN.Cloud.Caddy.Services.Dtos.Caddy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

internal class CaddyService(HttpClient httpClient, IConfiguration configuration, ILogger<CaddyService>? logger = null) : ICaddyService
{
    // Nombre del logger de accesos: Caddy lo publica como "http.log.access.<nombre>".
    private const string AccessLoggerName = "access";

    // Si no se configura "Cloudflare:ApiToken", Caddy resuelve el placeholder con su variable de entorno.
    internal const string DefaultCloudflareApiToken = "{env.CLOUDFLARE_API_TOKEN}";

    // Serializa las modificaciones de la configuración de Caddy: solo una a la vez.
    private static readonly SemaphoreSlim RoutesSemaphore = new(1, 1);
    private static readonly object AccessLogs = new { default_logger_name = AccessLoggerName };

    // Dominios que siempre gestiona Caddy.
    internal static readonly string[] BaseTlsHosts =
    [
        "linapps.xyz",
        "*.linapps.xyz",
        "*.linsites.qzz.io",
        "*.db.linsites.qzz.io",
        // Motores de datos publicados por SNI: <id>.<motor>.linsites.qzz.io (un comodín por motor).
        "*.postgres.linsites.qzz.io",
        "*.mysql.linsites.qzz.io",
        "*.mongo.linsites.qzz.io",
        "*.redis.linsites.qzz.io",
        "*.valkey.linsites.qzz.io",
        "*.rabbitmq.linsites.qzz.io"
    ];

    // Token de la API de Cloudflare para los retos DNS-01, leído desde la configuración (appsettings).
    private readonly string _cloudflareApiToken = string.IsNullOrWhiteSpace(configuration["Cloudflare:ApiToken"])
        ? DefaultCloudflareApiToken
        : configuration["Cloudflare:ApiToken"]!.Trim();

    private readonly string _caddyAdminBaseUrl = configuration["Caddy:AdminBaseUrl"] ?? "http://127.0.0.1:2019";

    // CA ACME de las políticas adicionales (p. ej. staging de Let's Encrypt); vacío = CA por defecto de Caddy.
    private readonly string? _acmeCa = string.IsNullOrWhiteSpace(configuration["Tls:AcmeCa"]) ? null : configuration["Tls:AcmeCa"]!.Trim();

    public async Task<bool> CreateRoute(CaddyRoute route)
    {
        return await WithRoutesLock(() => UpsertRoute(route));
    }

    public async Task<bool> DeleteRoute(string host)
    {
        return await WithRoutesLock(() => RemoveRoute(host));
    }

    public async Task<bool> LoadConfig(List<CaddyRoute> routes, IReadOnlyList<CertificatePolicyEntity> policies)
    {
        return await WithRoutesLock(() => LoadFullConfig(routes, policies));
    }

    public async Task<bool> ApplyTlsAsync(IReadOnlyList<CertificatePolicyEntity> policies)
    {
        return await WithRoutesLock(() => ReplaceTlsApp(policies));
    }

    // Es idempotente; sirve para nodos sin rutas, donde no se hace /load al arrancar.
    public async Task<bool> EnsureAccessLogging()
    {
        await RoutesSemaphore.WaitAsync();
        try
        {
            return await ConfigureAccessLogging();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "No se pudo configurar el logging de accesos en Caddy.");
            return false;
        }
        finally
        {
            RoutesSemaphore.Release();
        }
    }

    public async Task<bool> EnsureCertificateHosts(IEnumerable<string> hosts)
    {
        var needed = hosts
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();

        if (needed.Count == 0)
            return true;

        return await WithRoutesLock(() => AddCertificateHosts(needed));
    }

    public async Task<bool> UpsertTcpServer(string name, CaddyTcpServer server)
    {
        // Si el app layer4 aún no existe, se crea junto con el server.
        return await WithRoutesLock(async () =>
            await SetConfig($"{_caddyAdminBaseUrl}/config/apps/layer4/servers/{Uri.EscapeDataString(name)}", server)
            || await SetConfig($"{_caddyAdminBaseUrl}/config/apps/layer4", new { servers = new Dictionary<string, CaddyTcpServer> { [name] = server } }));
    }

    public async Task<bool> DeleteTcpServer(string name)
    {
        return await WithRoutesLock(() => RemoveTcpServer(name));
    }

    public async Task<bool> ReplaceTcpServers(Dictionary<string, CaddyTcpServer> servers)
    {
        return await WithRoutesLock(() => SetConfig($"{_caddyAdminBaseUrl}/config/apps/layer4", new { servers }));
    }

    public async Task<string> GetVersion()
    {
        try
        {
            var response = await httpClient.GetAsync($"{_caddyAdminBaseUrl}/version");
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : "Unknown (Caddy Not Responding)";
        }
        catch
        {
            return "Unknown (Network Error)";
        }
    }

    private async Task<bool> UpsertRoute(CaddyRoute route)
    {
        var urlRoutes = $"{_caddyAdminBaseUrl}/config/apps/http/servers/srv0/routes";
        var listResponse = await httpClient.GetAsync(urlRoutes);

        // Sin srv0 o sin rutas (Caddy responde 200 con "null"): se crea el server completo.
        var routes = listResponse.IsSuccessStatusCode
            ? await listResponse.Content.ReadFromJsonAsync<List<CaddyRoute>>()
            : null;

        if (routes is null)
        {
            await InitializeInfrastructure();
            var bootstrapResponse = await httpClient.PostAsJsonAsync(urlRoutes, route);
            return bootstrapResponse.IsSuccessStatusCode;
        }

        var hosts = route.Match.SelectMany(m => m.Host).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!UpsertRouteInList(routes, route, hosts))
            routes.Add(route);

        var patchResponse = await httpClient.PatchAsJsonAsync(urlRoutes, routes);
        return patchResponse.IsSuccessStatusCode;
    }

    private async Task<bool> RemoveRoute(string host)
    {
        var urlRoutes = $"{_caddyAdminBaseUrl}/config/apps/http/servers/srv0/routes";
        var listResponse = await httpClient.GetAsync(urlRoutes);

        if (!listResponse.IsSuccessStatusCode)
            return false;

        var routes = await listResponse.Content.ReadFromJsonAsync<List<CaddyRoute>>() ?? [];
        RemoveRouteFromList(routes, host);

        var patchResponse = await httpClient.PatchAsJsonAsync(urlRoutes, routes);
        return patchResponse.IsSuccessStatusCode;
    }

    private async Task<bool> LoadFullConfig(List<CaddyRoute> routes, IReadOnlyList<CertificatePolicyEntity> policies)
    {
        var url = $"{_caddyAdminBaseUrl}/load";

        // /load reemplaza toda la configuración: se conserva el app layer4 (TCP) vigente.
        var layer4 = await GetLayer4Config();

        // Sin app tls legible se parte solo de la base: la política 0 se reconstruye igualmente.
        var tlsHosts = WithBaseHosts(await GetPlatformHosts() ?? []);

        var tls = BuildTlsApp(tlsHosts, policies, _acmeCa, _cloudflareApiToken);
        var admin = new { listen = "0.0.0.0:2019" };

        var response = await httpClient.PostAsJsonAsync(url, new { admin, logging = BuildLogging(), apps = BuildApps(layer4, routes, tls, true) });
        if (response.IsSuccessStatusCode)
            return true;

        // Si Caddy rechaza el logging (p. ej. no puede crear el archivo de accesos), las rutas se cargan
        // igual sin telemetría (y sin access log, para no volcar cada solicitud al journal):
        // la disponibilidad de los sitios tiene prioridad.
        logger?.LogError("Caddy rechazó la configuración con logging de accesos ({Status}): {Body}. Se carga sin telemetría: las solicitudes NO se registrarán hasta corregirlo y reiniciar la API.", (int)response.StatusCode, await response.Content.ReadAsStringAsync());

        var fallback = await httpClient.PostAsJsonAsync(url, new { admin, apps = BuildApps(layer4, routes, tls, false) });
        if (!fallback.IsSuccessStatusCode)
            logger?.LogError("Caddy rechazó la configuración ({Status}): {Body}", (int)fallback.StatusCode, await fallback.Content.ReadAsStringAsync());

        return fallback.IsSuccessStatusCode;
    }

    // Reconstruye la app tls completa desde la política 0 vigente y las políticas indicadas.
    private async Task<bool> ReplaceTlsApp(IReadOnlyList<CertificatePolicyEntity> policies)
    {
        var platformHosts = await GetPlatformHosts();
        if (platformHosts is null)
        {
            logger?.LogError("No se pudieron leer los hosts de plataforma de Caddy; no se aplican las políticas de certificados.");
            return false;
        }

        var url = $"{_caddyAdminBaseUrl}/config/apps/tls";
        var tls = BuildTlsApp(WithBaseHosts(platformHosts), policies, _acmeCa, _cloudflareApiToken);

        var patch = await httpClient.PatchAsJsonAsync(url, tls);
        if (patch.IsSuccessStatusCode)
            return true;

        // PATCH falla si la app tls aún no existe; PUT la crea.
        var put = await httpClient.PutAsJsonAsync(url, tls);
        if (put.IsSuccessStatusCode)
            return true;

        logger?.LogError("Caddy rechazó la app tls con {Count} políticas adicionales ({Status}): {Body}", policies.Count, (int)patch.StatusCode, await patch.Content.ReadAsStringAsync());
        return false;
    }

    private async Task<bool> ConfigureAccessLogging()
    {
        var logging = await SetConfig($"{_caddyAdminBaseUrl}/config/logging", BuildLogging());
        if (!logging)
        {
            logger?.LogError("No se pudo configurar el logging de accesos en Caddy; revisa permisos de {Path}.", configuration["Telemetry:AccessLogPath"] ?? "/var/log/caddy/access.log");
            return false;
        }

        // Si srv0 no existe, no se crea aquí (un PUT dejaría un server sin listen ni routes):
        // CreateRoute lo crea completo, con el logging de accesos, al agregar la primera ruta.
        var srv0Url = $"{_caddyAdminBaseUrl}/config/apps/http/servers/srv0";
        var current = await httpClient.GetAsync(srv0Url);
        if (!current.IsSuccessStatusCode || (await current.Content.ReadAsStringAsync()).Trim() is "" or "null")
        {
            logger?.LogInformation("Caddy aún no tiene srv0: el logging de accesos se activará al crear la primera ruta.");
            return true;
        }

        var srv0 = await SetConfig($"{srv0Url}/logs", AccessLogs);
        if (!srv0)
            logger?.LogError("No se pudo activar el logging de accesos en srv0.");

        return srv0;
    }

    private async Task<bool> AddCertificateHosts(List<string> needed)
    {
        var current = await GetTlsHosts();

        if (current is null)
        {
            // Sin app tls (Caddy sin LoadConfig previo): se crea con la base y los hosts pedidos.
            var all = BaseTlsHosts.Concat(needed).Distinct().ToList();
            return await SetConfig($"{_caddyAdminBaseUrl}/config/apps/tls", BuildTlsApp(all, [], _acmeCa, _cloudflareApiToken));
        }

        foreach (var host in needed.Where(h => !IsCovered(h, current)))
        {
            if (!await AddCertificateHost(host))
                return false;
        }

        return true;
    }

    private async Task<bool> AddCertificateHost(string host)
    {
        var cert = await httpClient.PostAsJsonAsync($"{_caddyAdminBaseUrl}/config/apps/tls/certificates/automate", host);
        if (!cert.IsSuccessStatusCode)
            return false;

        var subject = await httpClient.PostAsJsonAsync($"{_caddyAdminBaseUrl}/config/apps/tls/automation/policies/0/subjects", host);
        return subject.IsSuccessStatusCode;
    }

    private async Task<bool> RemoveTcpServer(string name)
    {
        var url = $"{_caddyAdminBaseUrl}/config/apps/layer4/servers/{Uri.EscapeDataString(name)}";
        var response = await httpClient.DeleteAsync(url);
        if (response.IsSuccessStatusCode)
            return true;

        // Caddy responde error cuando la ruta no existe; se confirma consultándola.
        var check = await httpClient.GetAsync(url);
        return check.StatusCode == HttpStatusCode.NotFound
            || (check.IsSuccessStatusCode && (await check.Content.ReadAsStringAsync()).Trim() == "null");
    }

    // Logs de acceso en JSON a un archivo local con rotación (sin comprimir). El archivo es el búfer durable:
    // un agente (Vector) lo lee con checkpoint y lo envía a /api/telemetry/ingest, reintentando
    // mientras la API no esté disponible.
    private object BuildLogging()
    {
        var path = configuration["Telemetry:AccessLogPath"] ?? "/var/log/caddy/access.log";
        return new
        {
            logs = new Dictionary<string, object>
            {
                // El log por defecto (stderr) no repite los accesos.
                ["default"] = new { exclude = new[] { $"http.log.access.{AccessLoggerName}" } },
                [AccessLoggerName] = new
                {
                    writer = new
                    {
                        output = "file",
                        filename = path,
                        roll_size_mb = 100,
                        // Sin compresión: el agente (Vector) solo lee *.log, y un archivo rotado debe
                        // seguir legible por si la API o el agente estuvieron caídos al rotar.
                        roll_gzip = false,
                        roll_keep = 20,
                        roll_keep_days = 30
                    },
                    encoder = new { format = "json" },
                    include = new[] { $"http.log.access.{AccessLoggerName}" }
                }
            }
        };
    }

    // Hosts con certificado automático en Caddy, o null si el app tls no existe.
    private async Task<List<string>?> GetTlsHosts()
    {
        try
        {
            var response = await httpClient.GetAsync($"{_caddyAdminBaseUrl}/config/apps/tls/certificates/automate");
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<List<string>>() : null;
        }
        catch
        {
            return null;
        }
    }

    // Hosts de plataforma (subjects de la política 0) en la config viva: [] si Caddy aún no tiene app tls,
    // null si no se pudo leer. Los subjects de las políticas adicionales nunca están en la política 0.
    private async Task<List<string>?> GetPlatformHosts()
    {
        var response = await httpClient.GetAsync($"{_caddyAdminBaseUrl}/config/apps/tls");
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            return [];

        if (!response.IsSuccessStatusCode)
            return null;

        var body = await response.Content.ReadAsStringAsync();
        if (body.Trim() is "" or "null")
            return [];

        try
        {
            return ReadPlatformHosts(JsonNode.Parse(body));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            logger?.LogError(ex, "La app tls de Caddy no tiene el formato esperado.");
            return null;
        }
    }

    // PATCH reemplaza una ruta existente de la Admin API; si no existe, PUT la crea (PUT sobre una ruta existente responde 409).
    private async Task<bool> SetConfig(string url, object value)
    {
        var patch = await httpClient.PatchAsJsonAsync(url, value);
        if (patch.IsSuccessStatusCode)
            return true;

        var put = await httpClient.PutAsJsonAsync(url, value);
        return put.IsSuccessStatusCode;
    }

    private async Task<JsonNode> GetLayer4Config()
    {
        var node = await TryGetLayer4Node();
        return node is JsonObject layer4 ? layer4 : new JsonObject { ["servers"] = new JsonObject() };
    }

    private async Task<JsonNode?> TryGetLayer4Node()
    {
        try
        {
            var response = await httpClient.GetAsync($"{_caddyAdminBaseUrl}/config/apps/layer4");
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JsonNode>() : null;
        }
        catch
        {
            // Sin layer4 vigente (o Caddy sin el módulo): se parte de un app vacío.
            return null;
        }
    }

    private async Task InitializeInfrastructure()
    {
        try
        {
            await CreateBaseServer();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Error de inicialización de Caddy.");
        }
    }

    private async Task CreateBaseServer()
    {
        await httpClient.PutAsJsonAsync($"{_caddyAdminBaseUrl}/config/apps", new { });
        await httpClient.PutAsJsonAsync($"{_caddyAdminBaseUrl}/config/apps/http", new { servers = new { } });

        var srv0Config = new
        {
            listen = new[] { ":80", ":443" },
            routes = new object[] { },
            logs = AccessLogs
        };
        await SetConfig($"{_caddyAdminBaseUrl}/config/apps/http/servers/srv0", srv0Config);
        if (!await SetConfig($"{_caddyAdminBaseUrl}/config/logging", BuildLogging()))
            logger?.LogError("No se pudo configurar el logging de accesos en Caddy.");
    }

    private static async Task<bool> WithRoutesLock(Func<Task<bool>> action)
    {
        await RoutesSemaphore.WaitAsync();
        try
        {
            return await action();
        }
        catch
        {
            return false;
        }
        finally
        {
            RoutesSemaphore.Release();
        }
    }

    // Busca recursivamente (routes y subroutes de cada handle) la ruta que coincide con los hosts
    // y la reemplaza en su lugar. Devuelve true si se realizó el reemplazo.
    private static bool UpsertRouteInList(List<CaddyRoute> routes, CaddyRoute replacement, HashSet<string> hosts)
    {
        for (var i = 0; i < routes.Count; i++)
        {
            if (TryReplaceAt(routes, i, replacement, hosts))
                return true;
        }

        return false;
    }

    private static bool TryReplaceAt(List<CaddyRoute> routes, int index, CaddyRoute replacement, HashSet<string> hosts)
    {
        if (routes[index].Match.Any(m => m.Host.Any(h => hosts.Contains(h))))
        {
            routes[index] = replacement;
            return true;
        }

        return routes[index].Handle.Any(h => h.Routes is not null && UpsertRouteInList(h.Routes, replacement, hosts));
    }

    // Elimina recursivamente la primera ruta que coincide con el host dado.
    private static void RemoveRouteFromList(List<CaddyRoute> routes, string host)
    {
        for (var i = routes.Count - 1; i >= 0; i--)
        {
            if (TryRemoveAt(routes, i, host))
                return;
        }
    }

    private static bool TryRemoveAt(List<CaddyRoute> routes, int index, string host)
    {
        if (routes[index].Match.Any(m => m.Host.Any(h => h.Equals(host, StringComparison.OrdinalIgnoreCase))))
        {
            routes.RemoveAt(index);
            return true;
        }

        foreach (var handle in routes[index].Handle.Where(h => h.Routes is not null))
            RemoveRouteFromList(handle.Routes!, host);

        return false;
    }

    private static object BuildApps(JsonNode layer4, List<CaddyRoute> routes, object tls, bool accessLogs)
    {
        return new
        {
            layer4,
            http = new
            {
                servers = new
                {
                    srv0 = accessLogs
                        ? new { listen = new[] { ":80", ":443" }, routes, logs = AccessLogs }
                        : (object)new { listen = new[] { ":80", ":443" }, routes }
                }
            },
            tls
        };
    }

    // Política 0 (plataforma, DNS-01 Cloudflare) primero y luego una por política persistida (D12).
    // Un subject solo puede estar en una política: el de una política adicional sale de la 0 y, entre
    // políticas, gana la primera. Las políticas sin subjects se omiten porque Caddy las trataría como comodín total.
    internal static JsonObject BuildTlsApp(IEnumerable<string> platformHosts, IReadOnlyList<CertificatePolicyEntity> policies, string? acmeCa = null, string cloudflareApiToken = DefaultCloudflareApiToken)
    {
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var additional = policies
            .Select(p => (Policy: p, Subjects: ParseSubjects(p.SubjectsJson).Where(claimed.Add).ToList()))
            .Where(e => e.Subjects.Count > 0)
            .Select(e => BuildPolicy(e.Policy, e.Subjects, acmeCa, cloudflareApiToken))
            .ToList();

        var hosts = platformHosts
            .Select(h => h.Trim().ToLowerInvariant())
            .Where(h => h.Length > 0 && !claimed.Contains(h))
            .Distinct()
            .ToList();

        JsonArray automationPolicies = [BuildPlatformPolicy(hosts, cloudflareApiToken), .. additional];

        return new JsonObject
        {
            ["certificates"] = new JsonObject { ["automate"] = ToJsonArray(hosts.Concat(claimed)) },
            ["automation"] = new JsonObject { ["policies"] = automationPolicies }
        };
    }

    internal static bool IsCovered(string host, IEnumerable<string> managed)
    {
        var dot = host.IndexOf('.');
        var wildcard = dot > 0 ? $"*{host[dot..]}" : null;

        return managed.Any(m => m.Equals(host, StringComparison.OrdinalIgnoreCase)
            || (wildcard is not null && m.Equals(wildcard, StringComparison.OrdinalIgnoreCase)));
    }

    private static List<string> WithBaseHosts(IEnumerable<string> hosts)
    {
        return [.. BaseTlsHosts.Concat(hosts.Except(BaseTlsHosts))];
    }

    private static List<string> ReadPlatformHosts(JsonNode? tls)
    {
        var subjects = tls?["automation"]?["policies"] is JsonArray { Count: > 0 } policies
            ? policies[0]?["subjects"]
            : tls?["certificates"]?["automate"];

        return subjects is JsonArray array ? [.. array.OfType<JsonValue>().Select(v => v.ToString())] : [];
    }

    internal static List<string> ParseSubjects(string subjectsJson)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(subjectsJson)?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToLowerInvariant())
                .ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static JsonObject BuildPlatformPolicy(List<string> hosts, string cloudflareApiToken)
    {
        return new JsonObject
        {
            ["subjects"] = ToJsonArray(hosts),
            ["issuers"] = new JsonArray(new JsonObject
            {
                ["module"] = "acme",
                ["challenges"] = new JsonObject { ["dns"] = BuildCloudflareDns(cloudflareApiToken) }
            })
        };
    }

    private static JsonObject BuildPolicy(CertificatePolicyEntity policy, List<string> subjects, string? acmeCa, string cloudflareApiToken)
    {
        var issuer = new JsonObject { ["module"] = "acme" };
        if (acmeCa is not null)
            issuer["ca"] = acmeCa;

        // Wildcard: solo DNS-01, delegado por CNAME a la zona de retos (override_domain).
        if (policy.Kind == CertificatePolicyKind.Wildcard)
            issuer["challenges"] = BuildDelegatedDnsChallenges(policy.ChallengeDomain, cloudflareApiToken);

        return new JsonObject
        {
            ["subjects"] = ToJsonArray(subjects),
            ["issuers"] = new JsonArray(issuer)
        };
    }

    private static JsonObject BuildDelegatedDnsChallenges(string? challengeDomain, string cloudflareApiToken)
    {
        var dns = BuildCloudflareDns(cloudflareApiToken);
        dns["override_domain"] = challengeDomain;

        return new JsonObject
        {
            ["http"] = new JsonObject { ["disabled"] = true },
            ["tls-alpn"] = new JsonObject { ["disabled"] = true },
            ["dns"] = dns
        };
    }

    private static JsonObject BuildCloudflareDns(string cloudflareApiToken)
    {
        return new JsonObject
        {
            ["provider"] = new JsonObject
            {
                ["name"] = "cloudflare",
                ["api_token"] = cloudflareApiToken
            }
        };
    }

    private static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        return [.. values.Select(v => (JsonNode?)JsonValue.Create(v))];
    }
}

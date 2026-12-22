using System.Text.Json;
using System.Text.Json.Nodes;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Enums;

namespace LIN.Cloud.Caddy.Services.Builders;

// Construye y lee la app tls de Caddy: la política 0 (plataforma) y las políticas de certificados adicionales.
internal static class CaddyTlsAppBuilder
{
    // Si no se configura "Cloudflare:ApiToken", Caddy resuelve el placeholder con su variable de entorno.
    internal const string DefaultCloudflareApiToken = "{env.CLOUDFLARE_API_TOKEN}";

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

    // Política 0 (plataforma, DNS-01 Cloudflare) primero y luego una por política persistida (D12).
    // Un subject solo puede estar en una política: el de una política adicional sale de la 0 y, entre
    // políticas, gana la primera. Las políticas sin subjects se omiten porque Caddy las trataría como comodín total.
    internal static JsonObject Build(IEnumerable<string> platformHosts, IReadOnlyList<CertificatePolicyEntity> policies, string? acmeCa = null, string cloudflareApiToken = DefaultCloudflareApiToken)
    {
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var additional = policies
            .Select(p => (Policy: p, Subjects: ParseSubjects(p.SubjectsJson).Where(claimed.Add).ToList()))
            .Where(p => p.Subjects.Count > 0)
            .Select(p => BuildPolicy(p.Policy, p.Subjects, acmeCa, cloudflareApiToken))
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

    internal static List<string> WithBaseHosts(IEnumerable<string> hosts)
    {
        return [.. BaseTlsHosts.Concat(hosts.Except(BaseTlsHosts))];
    }

    // Subjects de la política 0; si no hay políticas, los hosts con certificado automático.
    internal static List<string> ReadPlatformHosts(JsonNode? tls)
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

    // Un host está cubierto si aparece tal cual o si lo cubre el comodín de su dominio padre.
    internal static bool IsCovered(string host, IEnumerable<string> managed)
    {
        var dot = host.IndexOf('.');
        var wildcard = dot > 0 ? $"*{host[dot..]}" : null;

        return managed.Any(m => m.Equals(host, StringComparison.OrdinalIgnoreCase) || m.Equals(wildcard, StringComparison.OrdinalIgnoreCase));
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

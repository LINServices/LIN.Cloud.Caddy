using System.Net;
using System.Text.Json.Nodes;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Enumerations;
using LIN.Cloud.Caddy.Services.Dtos.Caddy;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using Microsoft.Extensions.Configuration;
using Moq;
using Moq.Protected;

namespace LIN.Cloud.Caddy.Test;

public class CaddyTlsTests
{
    private const string AdminBaseUrl = "http://localhost:2019";

    private readonly Mock<HttpMessageHandler> _handlerMock = new();
    private readonly List<(HttpMethod Method, string Url, string Body)> _requests = [];

    private static readonly CertificatePolicyEntity Wildcard = new()
    {
        Id = "wc_7",
        Kind = CertificatePolicyKind.Wildcard,
        SubjectsJson = "[\"*.miapp.com\",\"miapp.com\"]",
        ChallengeDomain = "abc123.acme.linsites.qzz.io"
    };

    private static readonly CertificatePolicyEntity Individual = new()
    {
        Id = "ind_42",
        Kind = CertificatePolicyKind.Individual,
        SubjectsJson = "[\"pg1.otra.com\"]"
    };

    [Fact]
    public void BuildTlsApp_WithWildcardAndIndividual_ProducesExpectedJson()
    {
        // Acción
        var tls = CaddyService.BuildTlsApp(["linapps.xyz", "*.linapps.xyz"], [Wildcard, Individual]);

        // Verificación
        var expected = JsonNode.Parse("""
        {
          "certificates": { "automate": ["linapps.xyz", "*.linapps.xyz", "*.miapp.com", "miapp.com", "pg1.otra.com"] },
          "automation": {
            "policies": [
              {
                "subjects": ["linapps.xyz", "*.linapps.xyz"],
                "issuers": [ { "module": "acme", "challenges": { "dns": { "provider": { "name": "cloudflare", "api_token": "{env.CLOUDFLARE_API_TOKEN}" } } } } ]
              },
              {
                "subjects": ["*.miapp.com", "miapp.com"],
                "issuers": [ {
                  "module": "acme",
                  "challenges": {
                    "http": { "disabled": true },
                    "tls-alpn": { "disabled": true },
                    "dns": { "provider": { "name": "cloudflare", "api_token": "{env.CLOUDFLARE_API_TOKEN}" }, "override_domain": "abc123.acme.linsites.qzz.io" }
                  }
                } ]
              },
              {
                "subjects": ["pg1.otra.com"],
                "issuers": [ { "module": "acme" } ]
              }
            ]
          }
        }
        """);
        Assert.True(JsonNode.DeepEquals(expected, tls), tls.ToJsonString());
    }

    [Fact]
    public void BuildTlsApp_WithAcmeCa_AddsCaOnlyToAdditionalPolicies()
    {
        // Acción
        var tls = CaddyService.BuildTlsApp(["linapps.xyz"], [Wildcard, Individual], "https://acme-staging-v02.api.letsencrypt.org/directory");

        // Verificación
        var policies = tls["automation"]!["policies"]!.AsArray();
        Assert.Null(policies[0]!["issuers"]![0]!["ca"]);
        Assert.Equal("https://acme-staging-v02.api.letsencrypt.org/directory", policies[1]!["issuers"]![0]!["ca"]!.GetValue<string>());
        Assert.Equal("https://acme-staging-v02.api.letsencrypt.org/directory", policies[2]!["issuers"]![0]!["ca"]!.GetValue<string>());
    }

    [Fact]
    public void BuildTlsApp_SubjectInSeveralPolicies_AppearsOnlyOnce()
    {
        // Preparación
        var duplicated = new CertificatePolicyEntity { Id = "ind_9", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.otra.com\"]" };
        var empty = new CertificatePolicyEntity { Id = "ind_10", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[]" };

        // Acción
        var tls = CaddyService.BuildTlsApp(["linapps.xyz", "pg1.otra.com", "linapps.xyz"], [Individual, duplicated, empty]);

        // Verificación
        var policies = tls["automation"]!["policies"]!.AsArray();
        Assert.Equal(2, policies.Count);
        Assert.Equal(["linapps.xyz"], Strings(policies[0]!["subjects"]));
        Assert.Equal(["pg1.otra.com"], Strings(policies[1]!["subjects"]));
        Assert.Equal(["linapps.xyz", "pg1.otra.com"], Strings(tls["certificates"]!["automate"]));
    }

    [Fact]
    public async Task ApplyTlsAsync_PatchesTlsAppWithLivePlatformHostsAndPolicies()
    {
        // Preparación: la política 0 viva tiene un host TCP añadido por EnsureCertificateHosts y una política antigua.
        var live = """
        {
          "certificates": { "automate": ["linapps.xyz", "db1.postgres.linsites.qzz.io", "old.cliente.com"] },
          "automation": { "policies": [ { "subjects": ["linapps.xyz", "db1.postgres.linsites.qzz.io"] }, { "subjects": ["old.cliente.com"] } ] }
        }
        """;
        var service = CreateService(request => request.Method == HttpMethod.Get ? Json(live) : new HttpResponseMessage(HttpStatusCode.OK));

        // Acción
        var result = await service.ApplyTlsAsync([Individual]);

        // Verificación
        Assert.True(result);
        var patch = Assert.Single(_requests, r => r.Method == HttpMethod.Patch);
        Assert.Equal($"{AdminBaseUrl}/config/apps/tls", patch.Url);

        var body = JsonNode.Parse(patch.Body)!;
        var policies = body["automation"]!["policies"]!.AsArray();
        Assert.Equal(2, policies.Count);
        var platform = Strings(policies[0]!["subjects"]);
        Assert.Contains("db1.postgres.linsites.qzz.io", platform);
        Assert.Contains("*.linsites.qzz.io", platform);
        Assert.DoesNotContain("old.cliente.com", platform);
        Assert.Equal(["pg1.otra.com"], Strings(policies[1]!["subjects"]));
        Assert.DoesNotContain(_requests, r => r.Method == HttpMethod.Put || r.Url.EndsWith("/load"));
    }

    [Fact]
    public async Task ApplyTlsAsync_WithoutTlsApp_CreatesItWithPut()
    {
        // Preparación
        var service = CreateService(request => request.Method == HttpMethod.Get
            ? Json("null")
            : new HttpResponseMessage(request.Method == HttpMethod.Put ? HttpStatusCode.OK : HttpStatusCode.BadRequest));

        // Acción
        var result = await service.ApplyTlsAsync([Individual]);

        // Verificación
        Assert.True(result);
        var put = Assert.Single(_requests, r => r.Method == HttpMethod.Put);
        Assert.Equal($"{AdminBaseUrl}/config/apps/tls", put.Url);
        Assert.Contains("linapps.xyz", Strings(JsonNode.Parse(put.Body)!["automation"]!["policies"]![0]!["subjects"]));
    }

    [Fact]
    public async Task ApplyTlsAsync_CaddyRejects_ReturnsFalse()
    {
        // Preparación
        var service = CreateService(request => request.Method == HttpMethod.Get ? Json("null") : new HttpResponseMessage(HttpStatusCode.BadRequest));

        // Acción
        var result = await service.ApplyTlsAsync([Individual]);

        // Verificación
        Assert.False(result);
    }

    [Fact]
    public async Task ApplyTlsAsync_PlatformHostsUnreadable_DoesNotPatch()
    {
        // Preparación
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        // Acción
        var result = await service.ApplyTlsAsync([Individual]);

        // Verificación
        Assert.False(result);
        Assert.DoesNotContain(_requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task LoadConfig_WithPolicies_LoadIncludesPolicy0AndPolicies()
    {
        // Preparación
        var service = CreateService(request => request.Method == HttpMethod.Get ? Json("null") : new HttpResponseMessage(HttpStatusCode.OK));

        // Acción
        var result = await service.LoadConfig([new CaddyRoute { Id = "1" }], [Wildcard, Individual]);

        // Verificación
        Assert.True(result);
        var load = Assert.Single(_requests, r => r.Method == HttpMethod.Post);
        Assert.Equal($"{AdminBaseUrl}/load", load.Url);

        var policies = JsonNode.Parse(load.Body)!["apps"]!["tls"]!["automation"]!["policies"]!.AsArray();
        Assert.Equal(3, policies.Count);
        Assert.Contains("linapps.xyz", Strings(policies[0]!["subjects"]));
        Assert.Equal(["*.miapp.com", "miapp.com"], Strings(policies[1]!["subjects"]));
        Assert.Equal(["pg1.otra.com"], Strings(policies[2]!["subjects"]));
    }

    private CaddyService CreateService(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        _handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>(async (request, _) =>
            {
                var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();
                _requests.Add((request.Method, request.RequestUri!.ToString(), body));
                return respond(request);
            });

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Caddy:AdminBaseUrl"] = AdminBaseUrl })
            .Build();

        return new CaddyService(new HttpClient(_handlerMock.Object), configuration);
    }

    private static HttpResponseMessage Json(string body)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private static List<string> Strings(JsonNode? array)
    {
        return [.. array!.AsArray().Select(n => n!.GetValue<string>())];
    }
}

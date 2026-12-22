using LIN.Cloud.Caddy.Models.Dtos.Certificates;
using LIN.Cloud.Caddy.Models.Dtos.Certificates.Requests;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Enums;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Constants;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using LIN.Cloud.Caddy.Services.Services.Certificates;
using LIN.Cloud.Caddy.Services.Services.Certificates.Implementations;
using LIN.Cloud.Caddy.Test.Repositories.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test.Services.Certificates;

public class CertificatePolicyServiceTests
{
    private const string ChallengeDomain = "abc123.acme.linsites.qzz.io";

    private readonly InMemoryCertificatePolicyRepository _policies = new();
    private readonly Mock<IRouteRepository> _routeRepositoryMock = new();
    private readonly Mock<ITcpRouteRepository> _tcpRouteRepositoryMock = new();
    private readonly Mock<ICaddyService> _caddyServiceMock = new();
    private readonly Mock<ICertificateStorageReader> _storageReaderMock = new();
    private readonly CertificatePolicyService _service;

    public CertificatePolicyServiceTests()
    {
        _routeRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);
        _tcpRouteRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(true);

        _service = new CertificatePolicyService(_policies, _routeRepositoryMock.Object, _tcpRouteRepositoryMock.Object, _caddyServiceMock.Object, _storageReaderMock.Object);
    }

    [Fact]
    public async Task Upsert_Wildcard_SavesAndAppliesAllPoliciesAsync()
    {
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.otra.com\"]" });

        var result = await _service.UpsertAsync("wc_1", new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com", "miapp.com"], ChallengeDomain, "res:5"));

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(["*.miapp.com", "miapp.com"], result.Value!.Subjects);
        Assert.Equal(ChallengeDomain, result.Value.ChallengeDomain);
        Assert.Equal("res:5", result.Value.Owner);
        Assert.Equal(2, _policies.Rows.Count);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.Is<IReadOnlyList<CertificatePolicyEntity>>(l => l.Count == 2)), Times.Once);
    }

    [Fact]
    public async Task Upsert_WildcardWithoutChallengeDomain_ReturnsInvalidPolicyAsync()
    {
        var result = await _service.UpsertAsync("wc_1", new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com"]));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.InvalidPolicy, result.Error);
        Assert.Empty(_policies.Rows);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Theory]
    [InlineData(CertificatePolicyKind.Wildcard, new[] { "miapp.com" }, ChallengeDomain)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "*.miapp.com" }, null)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "pg1.miapp.com" }, ChallengeDomain)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "PG1.miapp.com" }, null)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "a.com", "b.com", "c.com" }, null)]
    [InlineData(CertificatePolicyKind.Individual, new string[0], null)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "a.com", "a.com" }, null)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "localhost" }, null)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "a..b.com" }, null)]
    [InlineData(CertificatePolicyKind.Individual, new[] { "-x.miapp.com" }, null)]
    [InlineData(CertificatePolicyKind.Wildcard, new[] { "*.*.miapp.com" }, ChallengeDomain)]
    [InlineData(CertificatePolicyKind.Wildcard, new[] { "x*.miapp.com" }, ChallengeDomain)]
    [InlineData((CertificatePolicyKind)7, new[] { "pg1.miapp.com" }, null)]
    public async Task Upsert_InvalidRequest_ReturnsInvalidPolicyAsync(CertificatePolicyKind kind, string[] subjects, string? challengeDomain)
    {
        var result = await _service.UpsertAsync("pol_1", new CertificatePolicyRequest(kind, subjects, challengeDomain));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.InvalidPolicy, result.Error);
        Assert.Empty(_policies.Rows);
    }

    [Fact]
    public async Task Upsert_SubjectInOtherPolicy_ReturnsSubjectOwnedByOtherAsync()
    {
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]" });

        var result = await _service.UpsertAsync("ind_2", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.SubjectOwnedByOther, result.Error);
        Assert.Single(_policies.Rows);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Theory]
    [InlineData("linapps.xyz")]
    [InlineData("*.linapps.xyz")]
    [InlineData("app.linapps.xyz")]
    [InlineData("db1.postgres.linsites.qzz.io")]
    public async Task Upsert_SubjectInBaseTlsHosts_ReturnsSubjectOwnedByOtherAsync(string subject)
    {
        var kind = subject.StartsWith('*') ? CertificatePolicyKind.Wildcard : CertificatePolicyKind.Individual;

        var result = await _service.UpsertAsync("pol_1", new CertificatePolicyRequest(kind, [subject], kind == CertificatePolicyKind.Wildcard ? ChallengeDomain : null));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.SubjectOwnedByOther, result.Error);
    }

    [Fact]
    public async Task Upsert_SubjectInPlatformHttpRoute_ReturnsSubjectOwnedByOtherAsync()
    {
        _routeRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "r1", Host = "panel.miapp.com" }]);

        var result = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["panel.miapp.com"]));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.SubjectOwnedByOther, result.Error);
    }

    [Fact]
    public async Task Upsert_SubjectInPlatformTcpRoute_ReturnsSubjectOwnedByOtherAsync()
    {
        _tcpRouteRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new TcpRouteEntity { Id = "t1", Host = "pg1.miapp.com", TerminateTls = true }]);

        var result = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.SubjectOwnedByOther, result.Error);
    }

    [Fact]
    public async Task Upsert_SubjectInManagedTcpRouteOrOwnedHttpRoute_SucceedsAsync()
    {
        _tcpRouteRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new TcpRouteEntity { Id = "sni_1", Host = "pg1.miapp.com", TerminateTls = true, ManagedCertificate = true }]);
        _routeRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "custom_1", Host = "miapp.com", Owner = "res:3" }]);

        var individual = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));
        var wildcard = await _service.UpsertAsync("wc_1", new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com", "miapp.com"], ChallengeDomain));

        Assert.True(individual.IsSuccess);
        Assert.True(wildcard.IsSuccess);
    }

    [Fact]
    public async Task Upsert_NewPolicyCaddyRejects_DeletesRowAndReturnsCaddyRejectedAsync()
    {
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        var result = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.CaddyRejected, result.Error);
        Assert.Null(result.Value);
        Assert.Empty(_policies.Rows);
    }

    [Fact]
    public async Task Upsert_ExistingPolicyCaddyRejects_RestoresRowAndReturnsCaddyRejectedAsync()
    {
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]", Owner = "res:1", CreatedAt = createdAt });
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        var result = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg2.miapp.com"], null, "res:2"));

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.CaddyRejected, result.Error);

        var row = Assert.Single(_policies.Rows);
        Assert.Equal("[\"pg1.miapp.com\"]", row.SubjectsJson);
        Assert.Equal("res:1", row.Owner);
        Assert.Equal(createdAt, row.CreatedAt);
    }

    [Fact]
    public async Task Upsert_SameIdSameData_IsIdempotentAsync()
    {
        var request = new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com", "miapp.com"], ChallengeDomain, "res:5");
        var first = await _service.UpsertAsync("wc_1", request);
        var updatedAt = _policies.Rows[0].UpdatedAt;

        var second = await _service.UpsertAsync("wc_1", request);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value, second.Value! with { Subjects = first.Value!.Subjects });
        Assert.Single(_policies.Rows);
        Assert.Equal(updatedAt, _policies.Rows[0].UpdatedAt);
    }

    [Fact]
    public async Task Delete_MissingPolicy_SucceedsAsync()
    {
        var result = await _service.DeleteAsync("ind_404");

        Assert.True(result.IsSuccess);
        Assert.Equal("ind_404", result.Value);
        Assert.Null(result.Error);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task Delete_ExistingPolicy_RemovesAndAppliesRemainingAsync()
    {
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]" });

        var result = await _service.DeleteAsync("ind_1");

        Assert.True(result.IsSuccess);
        Assert.Empty(_policies.Rows);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.Is<IReadOnlyList<CertificatePolicyEntity>>(l => l.Count == 0)), Times.Once);
    }

    [Fact]
    public async Task Delete_CaddyRejects_RestoresRowAndReturnsCaddyRejectedAsync()
    {
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]" });
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        var result = await _service.DeleteAsync("ind_1");

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.CaddyRejected, result.Error);
        Assert.Equal("ind_1", Assert.Single(_policies.Rows).Id);
    }

    [Fact]
    public async Task Status_MissingPolicy_ReturnsNotFoundAsync()
    {
        var result = await _service.StatusAsync("ind_404");

        Assert.False(result.IsSuccess);
        Assert.Equal(CertificatePolicyErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task Status_MapsEverySubjectThroughStorageReaderAsync()
    {
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "wc_1", Kind = CertificatePolicyKind.Wildcard, SubjectsJson = "[\"*.miapp.com\",\"miapp.com\"]", ChallengeDomain = ChallengeDomain });
        var notAfter = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        _storageReaderMock.Setup(r => r.Read("*.miapp.com")).Returns(new CertificateSubjectStatus("*.miapp.com", CertificateFileState.Present, notAfter.AddDays(-90), notAfter, "R11"));
        _storageReaderMock.Setup(r => r.Read("miapp.com")).Returns(new CertificateSubjectStatus("miapp.com", CertificateFileState.Missing, null, null, null));

        var result = await _service.StatusAsync("wc_1");

        Assert.True(result.IsSuccess);

        var status = result.Value!;
        Assert.Equal(CertificatePolicyKind.Wildcard, status.Kind);
        Assert.Equal(2, status.Subjects.Length);
        Assert.Equal(CertificateFileState.Present, status.Subjects[0].State);
        Assert.Equal(notAfter, status.Subjects[0].NotAfter);
        Assert.Equal(CertificateFileState.Missing, status.Subjects[1].State);
    }

    [Fact]
    public async Task ReadAll_ReturnsPersistedPoliciesAsync()
    {
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]", Owner = "res:1" });

        var policies = await _service.ReadAllAsync();

        var policy = Assert.Single(policies);
        Assert.Equal("ind_1", policy.Id);
        Assert.Equal(["pg1.miapp.com"], policy.Subjects);
    }
}

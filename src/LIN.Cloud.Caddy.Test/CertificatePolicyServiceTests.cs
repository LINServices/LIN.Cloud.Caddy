using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Enumerations;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos.Certificates;
using LIN.Cloud.Caddy.Services.Services;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test;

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
    public async Task Upsert_Wildcard_SavesAndAppliesAllPolicies()
    {
        // Preparación
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.otra.com\"]" });

        // Acción
        var (status, error, policy) = await _service.UpsertAsync("wc_1", new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com", "miapp.com"], ChallengeDomain, "res:5"));

        // Verificación
        Assert.Equal(200, status);
        Assert.Null(error);
        Assert.Equal(["*.miapp.com", "miapp.com"], policy!.Subjects);
        Assert.Equal(ChallengeDomain, policy.ChallengeDomain);
        Assert.Equal("res:5", policy.Owner);
        Assert.Equal(2, _policies.Rows.Count);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.Is<IReadOnlyList<CertificatePolicyEntity>>(l => l.Count == 2)), Times.Once);
    }

    [Fact]
    public async Task Upsert_WildcardWithoutChallengeDomain_Returns400()
    {
        // Acción
        var (status, error, _) = await _service.UpsertAsync("wc_1", new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com"]));

        // Verificación
        Assert.Equal(400, status);
        Assert.Equal(CertificatePolicyService.InvalidPolicy, error);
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
    public async Task Upsert_InvalidRequest_Returns400(CertificatePolicyKind kind, string[] subjects, string? challengeDomain)
    {
        // Acción
        var (status, error, _) = await _service.UpsertAsync("pol_1", new CertificatePolicyRequest(kind, subjects, challengeDomain));

        // Verificación
        Assert.Equal(400, status);
        Assert.Equal(CertificatePolicyService.InvalidPolicy, error);
        Assert.Empty(_policies.Rows);
    }

    [Fact]
    public async Task Upsert_SubjectInOtherPolicy_Returns409()
    {
        // Preparación
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]" });

        // Acción
        var (status, error, _) = await _service.UpsertAsync("ind_2", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));

        // Verificación
        Assert.Equal(409, status);
        Assert.Equal(CertificatePolicyService.SubjectOwnedByOther, error);
        Assert.Single(_policies.Rows);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Theory]
    [InlineData("linapps.xyz")]
    [InlineData("*.linapps.xyz")]
    [InlineData("app.linapps.xyz")]
    [InlineData("db1.postgres.linsites.qzz.io")]
    public async Task Upsert_SubjectInBaseTlsHosts_Returns409(string subject)
    {
        // Acción
        var kind = subject.StartsWith('*') ? CertificatePolicyKind.Wildcard : CertificatePolicyKind.Individual;
        var (status, error, _) = await _service.UpsertAsync("pol_1", new CertificatePolicyRequest(kind, [subject], kind == CertificatePolicyKind.Wildcard ? ChallengeDomain : null));

        // Verificación
        Assert.Equal(409, status);
        Assert.Equal(CertificatePolicyService.SubjectOwnedByOther, error);
    }

    [Fact]
    public async Task Upsert_SubjectInPlatformHttpRoute_Returns409()
    {
        // Preparación
        _routeRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "r1", Host = "panel.miapp.com" }]);

        // Acción
        var (status, error, _) = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["panel.miapp.com"]));

        // Verificación
        Assert.Equal(409, status);
        Assert.Equal(CertificatePolicyService.SubjectOwnedByOther, error);
    }

    [Fact]
    public async Task Upsert_SubjectInPlatformTcpRoute_Returns409()
    {
        // Preparación
        _tcpRouteRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new TcpRouteEntity { Id = "t1", Host = "pg1.miapp.com", TerminateTls = true }]);

        // Acción
        var (status, error, _) = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));

        // Verificación
        Assert.Equal(409, status);
        Assert.Equal(CertificatePolicyService.SubjectOwnedByOther, error);
    }

    [Fact]
    public async Task Upsert_SubjectInManagedTcpRouteOrOwnedHttpRoute_Returns200()
    {
        // Preparación
        _tcpRouteRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new TcpRouteEntity { Id = "sni_1", Host = "pg1.miapp.com", TerminateTls = true, ManagedCertificate = true }]);
        _routeRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "custom_1", Host = "miapp.com", Owner = "res:3" }]);

        // Acción
        var individual = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));
        var wildcard = await _service.UpsertAsync("wc_1", new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com", "miapp.com"], ChallengeDomain));

        // Verificación
        Assert.Equal(200, individual.Status);
        Assert.Equal(200, wildcard.Status);
    }

    [Fact]
    public async Task Upsert_NewPolicyCaddyRejects_DeletesRowAndReturns502()
    {
        // Preparación
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        // Acción
        var (status, error, policy) = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg1.miapp.com"]));

        // Verificación
        Assert.Equal(502, status);
        Assert.Equal(CertificatePolicyService.CaddyRejected, error);
        Assert.Null(policy);
        Assert.Empty(_policies.Rows);
    }

    [Fact]
    public async Task Upsert_ExistingPolicyCaddyRejects_RestoresRowAndReturns502()
    {
        // Preparación
        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]", Owner = "res:1", CreatedAt = createdAt });
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        // Acción
        var (status, error, _) = await _service.UpsertAsync("ind_1", new CertificatePolicyRequest(CertificatePolicyKind.Individual, ["pg2.miapp.com"], null, "res:2"));

        // Verificación
        Assert.Equal(502, status);
        Assert.Equal(CertificatePolicyService.CaddyRejected, error);
        var row = Assert.Single(_policies.Rows);
        Assert.Equal("[\"pg1.miapp.com\"]", row.SubjectsJson);
        Assert.Equal("res:1", row.Owner);
        Assert.Equal(createdAt, row.CreatedAt);
    }

    [Fact]
    public async Task Upsert_SameIdSameData_Returns200Idempotent()
    {
        // Preparación
        var request = new CertificatePolicyRequest(CertificatePolicyKind.Wildcard, ["*.miapp.com", "miapp.com"], ChallengeDomain, "res:5");
        var first = await _service.UpsertAsync("wc_1", request);
        var updatedAt = _policies.Rows[0].UpdatedAt;

        // Acción
        var second = await _service.UpsertAsync("wc_1", request);

        // Verificación
        Assert.Equal(200, first.Status);
        Assert.Equal(200, second.Status);
        Assert.Equal(first.Policy, second.Policy! with { Subjects = first.Policy!.Subjects });
        Assert.Single(_policies.Rows);
        Assert.Equal(updatedAt, _policies.Rows[0].UpdatedAt);
    }

    [Fact]
    public async Task Delete_MissingPolicy_Returns200()
    {
        // Acción
        var (status, error) = await _service.DeleteAsync("ind_404");

        // Verificación
        Assert.Equal(200, status);
        Assert.Null(error);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task Delete_ExistingPolicy_RemovesAndAppliesRemaining()
    {
        // Preparación
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]" });

        // Acción
        var (status, _) = await _service.DeleteAsync("ind_1");

        // Verificación
        Assert.Equal(200, status);
        Assert.Empty(_policies.Rows);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.Is<IReadOnlyList<CertificatePolicyEntity>>(l => l.Count == 0)), Times.Once);
    }

    [Fact]
    public async Task Delete_CaddyRejects_RestoresRowAndReturns502()
    {
        // Preparación
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]" });
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        // Acción
        var (status, error) = await _service.DeleteAsync("ind_1");

        // Verificación
        Assert.Equal(502, status);
        Assert.Equal(CertificatePolicyService.CaddyRejected, error);
        Assert.Equal("ind_1", Assert.Single(_policies.Rows).Id);
    }

    [Fact]
    public async Task Status_MissingPolicy_ReturnsNull()
    {
        // Acción
        var status = await _service.StatusAsync("ind_404");

        // Verificación
        Assert.Null(status);
    }

    [Fact]
    public async Task Status_MapsEverySubjectThroughStorageReader()
    {
        // Preparación
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "wc_1", Kind = CertificatePolicyKind.Wildcard, SubjectsJson = "[\"*.miapp.com\",\"miapp.com\"]", ChallengeDomain = ChallengeDomain });
        var notAfter = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        _storageReaderMock.Setup(r => r.Read("*.miapp.com")).Returns(new CertificateSubjectStatus("*.miapp.com", CertificateFileState.Present, notAfter.AddDays(-90), notAfter, "R11"));
        _storageReaderMock.Setup(r => r.Read("miapp.com")).Returns(new CertificateSubjectStatus("miapp.com", CertificateFileState.Missing, null, null, null));

        // Acción
        var status = await _service.StatusAsync("wc_1");

        // Verificación
        Assert.NotNull(status);
        Assert.Equal(CertificatePolicyKind.Wildcard, status.Kind);
        Assert.Equal(2, status.Subjects.Length);
        Assert.Equal(CertificateFileState.Present, status.Subjects[0].State);
        Assert.Equal(notAfter, status.Subjects[0].NotAfter);
        Assert.Equal(CertificateFileState.Missing, status.Subjects[1].State);
    }

    [Fact]
    public async Task ReadAll_ReturnsPersistedPolicies()
    {
        // Preparación
        _policies.Rows.Add(new CertificatePolicyEntity { Id = "ind_1", Kind = CertificatePolicyKind.Individual, SubjectsJson = "[\"pg1.miapp.com\"]", Owner = "res:1" });

        // Acción
        var policies = await _service.ReadAllAsync();

        // Verificación
        var policy = Assert.Single(policies);
        Assert.Equal("ind_1", policy.Id);
        Assert.Equal(["pg1.miapp.com"], policy.Subjects);
    }

    // Repositorio en memoria: las entidades devueltas son las mismas instancias (como las que sigue EF).
    private class InMemoryCertificatePolicyRepository : ICertificatePolicyRepository
    {
        public List<CertificatePolicyEntity> Rows { get; } = [];

        public Task<IReadOnlyList<CertificatePolicyEntity>> GetAllAsync()
        {
            return Task.FromResult<IReadOnlyList<CertificatePolicyEntity>>([.. Rows.OrderBy(p => p.Id)]);
        }

        public Task<CertificatePolicyEntity?> GetByIdAsync(string id)
        {
            return Task.FromResult(Rows.FirstOrDefault(p => p.Id == id));
        }

        public Task AddAsync(CertificatePolicyEntity policy)
        {
            Rows.Add(policy);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id)
        {
            Rows.RemoveAll(p => p.Id == id);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync()
        {
            return Task.CompletedTask;
        }
    }
}

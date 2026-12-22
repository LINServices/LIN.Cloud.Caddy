using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using LIN.Cloud.Caddy.Services.Services.Routes.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test.Services.Routes;

public class RouteServiceTests
{
    private readonly Mock<IRouteRepository> _repositoryMock;
    private readonly Mock<ICertificatePolicyRepository> _policyRepositoryMock;
    private readonly Mock<ICaddyService> _caddyServiceMock;
    private readonly RouteService _routeService;

    public RouteServiceTests()
    {
        _repositoryMock = new Mock<IRouteRepository>();
        _policyRepositoryMock = new Mock<ICertificatePolicyRepository>();
        _policyRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);
        _caddyServiceMock = new Mock<ICaddyService>();
        _routeService = new RouteService(_repositoryMock.Object, _policyRepositoryMock.Object, _caddyServiceMock.Object);
    }

    [Fact]
    public async Task CreateRegistration_Successful_ReturnsSuccessAsync()
    {
        var id = "test-id";
        var host = "test.domain.com";
        var port = 8080;
        var target = "192.168.1.10";

        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.AddAsync(It.IsAny<RouteEntity>())).Returns(Task.CompletedTask);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        var result = await _routeService.CreateRegistrationAsync(id, host, port, target);

        Assert.True(result.IsSuccess);
        Assert.Equal("Registration completed successfully.", result.Value);
        _repositoryMock.Verify(r => r.AddAsync(It.Is<RouteEntity>(e => e.Id == id && e.Host == host && e.Port == port && e.Target == target)), Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
        _caddyServiceMock.Verify(c => c.CreateRouteAsync(It.Is<CaddyRoute>(r => r.Id == host)), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_ExistingRoute_UpdatesAndReturnsSuccessAsync()
    {
        var id = "test-id";
        var host = "new.domain.com";
        var port = 9090;
        var target = "10.0.0.5";
        var existingEntity = new RouteEntity { Id = id, Host = "old.domain.com", Port = 8080, Target = "127.0.0.1" };

        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(existingEntity);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        var result = await _routeService.CreateRegistrationAsync(id, host, port, target);

        Assert.True(result.IsSuccess);
        Assert.Equal(host, existingEntity.Host);
        Assert.Equal(port, existingEntity.Port);
        Assert.Equal(target, existingEntity.Target);
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<RouteEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_CaddyFailure_ReturnsFailureAsync()
    {
        var id = "test-id";
        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync((RouteEntity?)null);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(false);

        var result = await _routeService.CreateRegistrationAsync(id, "host", 80, "127.0.0.1");

        Assert.False(result.IsSuccess);
        Assert.Equal("Caddy update failed; the database registration was rolled back.", result.Error);
    }

    [Fact]
    public async Task DeleteRegistration_Successful_ReturnsSuccessAsync()
    {
        var id = "test-id";
        var host = "test.domain.com";
        var entity = new RouteEntity { Id = id, Host = host, IsActive = true };
        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(entity);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([entity]);
        _caddyServiceMock.Setup(c => c.DeleteRouteAsync(host)).ReturnsAsync(true);
        _repositoryMock.Setup(r => r.DeleteAsync(id)).Returns(Task.CompletedTask);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);

        var result = await _routeService.DeleteRegistrationAsync(id);

        Assert.True(result.IsSuccess);
        // Era la única ruta activa del host: se retira el host completo de Caddy.
        _caddyServiceMock.Verify(c => c.DeleteRouteAsync(host), Times.Once);
        _repositoryMock.Verify(r => r.DeleteAsync(id), Times.Once);
    }

    [Fact]
    public async Task RestoreAll_CallsLoadConfigAsync()
    {
        var entities = new List<RouteEntity>
        {
            new() { Id = "1", Host = "h1", Port = 1 },
            new() { Id = "2", Host = "h2", Port = 2 }
        };
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(entities);
        _caddyServiceMock.Setup(c => c.LoadConfigAsync(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(true);

        var result = await _routeService.RestoreAllAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value);
        _caddyServiceMock.Verify(c => c.LoadConfigAsync(It.Is<List<CaddyRoute>>(l => l.Count == 2), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_HostOwnedByOtherOwner_ReturnsHostOwnedByOtherAsync()
    {
        var host = "anacafe.com";
        var other = new RouteEntity { Id = "custom_10_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_11_1")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([other]);

        var result = await _routeService.CreateRegistrationAsync("custom_11_1", host, 80, "10.0.0.2", owner: "res:11");

        Assert.False(result.IsSuccess);
        Assert.Equal("host_owned_by_other", result.Error);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_SameOwnerOtherId_JoinsUpstreamsAsync()
    {
        var host = "anacafe.com";
        var other = new RouteEntity { Id = "custom_10_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_2")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([other]);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        var result = await _routeService.CreateRegistrationAsync("custom_10_2", host, 8080, "10.0.0.2", owner: "res:10");

        Assert.True(result.IsSuccess);
        _repositoryMock.Verify(r => r.AddAsync(It.Is<RouteEntity>(e => e.Id == "custom_10_2" && e.Owner == "res:10")), Times.Once);
        _caddyServiceMock.Verify(c => c.CreateRouteAsync(It.Is<CaddyRoute>(r =>
            r.Id == host &&
            r.Handle[1].Upstreams!.Count == 2 &&
            r.Handle[1].Upstreams!.Any(u => u.Dial == "10.0.0.1:80") &&
            r.Handle[1].Upstreams!.Any(u => u.Dial == "10.0.0.2:8080"))), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_PlatformRouteWithoutOwner_RejectsOwnedRouteAsync()
    {
        var host = "app.linapps.xyz";
        var platform = new RouteEntity { Id = "app_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = null };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([platform]);

        var result = await _routeService.CreateRegistrationAsync("custom_10_1", host, 80, "10.0.0.2", owner: "res:10");

        Assert.False(result.IsSuccess);
        Assert.Equal("host_owned_by_other", result.Error);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_ReRegisterSameIdSameOwner_UpdatesRowAsync()
    {
        var host = "anacafe.com";
        var existing = new RouteEntity { Id = "custom_10_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync(existing);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([existing]);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        var result = await _routeService.CreateRegistrationAsync("custom_10_1", host, 9090, "10.0.0.9", owner: "res:10");

        Assert.True(result.IsSuccess);
        Assert.Equal(9090, existing.Port);
        Assert.Equal("10.0.0.9", existing.Target);
        Assert.Equal("res:10", existing.Owner);
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<RouteEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
        _caddyServiceMock.Verify(c => c.CreateRouteAsync(It.Is<CaddyRoute>(r =>
            r.Handle[1].Upstreams!.Count == 1 && r.Handle[1].Upstreams![0].Dial == "10.0.0.9:9090")), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_CustomIdWithoutOwner_ReturnsOwnerRequiredAsync()
    {
        var result = await _routeService.CreateRegistrationAsync("custom_5_9", "anacafe.com", 80, "10.0.0.1");

        Assert.False(result.IsSuccess);
        Assert.Equal("owner_required", result.Error);
        _repositoryMock.Verify(r => r.GetByIdAsync(It.IsAny<string>()), Times.Never);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_UpsertWithoutOwnerOverOwnedRow_KeepsOwnerAsync()
    {
        var existing = new RouteEntity { Id = "site_1", Host = "anacafe.com", Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("site_1")).ReturnsAsync(existing);

        var result = await _routeService.CreateRegistrationAsync("site_1", "anacafe.com", 8080, "10.0.0.2");

        Assert.False(result.IsSuccess);
        Assert.Equal("owner_required", result.Error);
        Assert.Equal("res:10", existing.Owner);
        Assert.Equal(80, existing.Port);
        Assert.Equal("10.0.0.1", existing.Target);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_CaddyFailureOnNewRow_DeletesRowAsync()
    {
        var host = "anacafe.com";
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([]);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(false);

        var result = await _routeService.CreateRegistrationAsync("custom_10_1", host, 80, "10.0.0.1", owner: "res:10");

        Assert.False(result.IsSuccess);
        _repositoryMock.Verify(r => r.AddAsync(It.Is<RouteEntity>(e => e.Id == "custom_10_1")), Times.Once);
        _repositoryMock.Verify(r => r.DeleteAsync("custom_10_1"), Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Exactly(2));
    }

    [Fact]
    public async Task RestoreAll_WithPolicies_PassesPoliciesToLoadConfigAsync()
    {
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "1", Host = "h1", Port = 1 }]);
        List<CertificatePolicyEntity> policies = [new() { Id = "ind_1", SubjectsJson = "[\"pg1.miapp.com\"]" }];
        _policyRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(policies);
        _caddyServiceMock.Setup(c => c.LoadConfigAsync(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(true);

        var result = await _routeService.RestoreAllAsync();

        Assert.True(result.IsSuccess);
        _caddyServiceMock.Verify(c => c.LoadConfigAsync(It.IsAny<List<CaddyRoute>>(), policies), Times.Once);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task RestoreAll_NoRoutesWithPolicies_AppliesTlsAsync()
    {
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);
        List<CertificatePolicyEntity> policies = [new() { Id = "ind_1", SubjectsJson = "[\"pg1.miapp.com\"]" }];
        _policyRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(policies);
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(policies)).ReturnsAsync(true);

        var result = await _routeService.RestoreAllAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(policies), Times.Once);
        _caddyServiceMock.Verify(c => c.LoadConfigAsync(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task RestoreAll_NoRoutesNoPolicies_DoesNotTouchCaddyAsync()
    {
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);

        var result = await _routeService.RestoreAllAsync();

        Assert.True(result.IsSuccess);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task CreateRegistration_CaddyFailureOnExistingRow_RestoresPreviousValuesAsync()
    {
        var existing = new RouteEntity { Id = "custom_10_1", Host = "old.com", Port = 80, Target = "10.0.0.1", IsActive = false, Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync(existing);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(false);

        var result = await _routeService.CreateRegistrationAsync("custom_10_1", "new.com", 9090, "10.0.0.9", owner: "res:11");

        Assert.False(result.IsSuccess);
        Assert.Equal("Caddy update failed; the database registration was rolled back.", result.Error);
        Assert.Equal("old.com", existing.Host);
        Assert.Equal(80, existing.Port);
        Assert.Equal("10.0.0.1", existing.Target);
        Assert.False(existing.IsActive);
        Assert.Equal("res:10", existing.Owner);
        _repositoryMock.Verify(r => r.DeleteAsync(It.IsAny<string>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateRegistration_RollbackFailure_ReportsItAsync()
    {
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(false);
        _repositoryMock.Setup(r => r.DeleteAsync("test-id")).ThrowsAsync(new TimeoutException("db down"));

        var result = await _routeService.CreateRegistrationAsync("test-id", "host", 80, "127.0.0.1");

        Assert.False(result.IsSuccess);
        Assert.Equal("Caddy update failed and the database registration could not be rolled back.", result.Error);
    }

    [Fact]
    public async Task CreateRegistration_QueryFailure_WritesNothingAsync()
    {
        _repositoryMock.Setup(r => r.GetByIdAsync("test-id")).ThrowsAsync(new TimeoutException("db down"));

        var result = await _routeService.CreateRegistrationAsync("test-id", "host", 80, "127.0.0.1");

        Assert.False(result.IsSuccess);
        Assert.Equal("Database query failed: db down", result.Error);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_SaveFailure_DoesNotTouchCaddyAsync()
    {
        _repositoryMock.Setup(r => r.SaveChangesAsync()).ThrowsAsync(new TimeoutException("db down"));

        var result = await _routeService.CreateRegistrationAsync("test-id", "host", 80, "127.0.0.1");

        Assert.False(result.IsSuccess);
        Assert.Equal("Database save failed: db down", result.Error);
        _caddyServiceMock.Verify(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>()), Times.Never);
    }

    [Fact]
    public async Task UpdateState_MissingRoute_ReturnsFailureAsync()
    {
        var result = await _routeService.UpdateStateAsync("missing", true);

        Assert.False(result.IsSuccess);
        Assert.Equal("Registration not found.", result.Error);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateState_ExistingRoute_ReportsCaddyOutcomeAsync(bool caddyAccepts)
    {
        var route = new RouteEntity { Id = "test-id", Host = "test.domain.com", Port = 80, IsActive = true };
        _repositoryMock.Setup(r => r.GetByIdAsync("test-id")).ReturnsAsync(route);
        _repositoryMock.Setup(r => r.GetAllByHostAsync("test.domain.com")).ReturnsAsync([route]);
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(caddyAccepts);

        var result = await _routeService.UpdateStateAsync("test-id", true);

        Assert.Equal(caddyAccepts, result.IsSuccess);
        Assert.Equal(caddyAccepts ? "State updated successfully." : null, result.Value);
        Assert.Equal(caddyAccepts ? null : "State was updated in the database, but the Caddy update failed.", result.Error);
        _repositoryMock.Verify(r => r.UpdateStateAsync("test-id", true), Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task DeleteRegistration_MissingRoute_ReturnsSuccessAsync()
    {
        var result = await _routeService.DeleteRegistrationAsync("missing");

        Assert.True(result.IsSuccess);
        Assert.Equal("Registration not found; nothing to delete.", result.Value);
        AssertNothingWritten();
    }

    [Fact]
    public async Task DeleteRegistration_CaddyFailure_KeepsRowAsync()
    {
        SetupHostWithTwoRoutes();
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync(false);

        var result = await _routeService.DeleteRegistrationAsync("site_1");

        Assert.False(result.IsSuccess);
        Assert.Equal("Caddy update failed; the registration was kept.", result.Error);
        _repositoryMock.Verify(r => r.DeleteAsync(It.IsAny<string>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteRegistration_DatabaseFailure_RepublishesHostAsync(bool republishFails)
    {
        List<int> publishedUpstreams = [];
        SetupHostWithTwoRoutes();
        _repositoryMock.Setup(r => r.SaveChangesAsync()).ThrowsAsync(new TimeoutException("db down"));
        _caddyServiceMock.Setup(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>())).ReturnsAsync((CaddyRoute r) =>
        {
            publishedUpstreams.Add(r.Handle[1].Upstreams!.Count);
            return !republishFails || publishedUpstreams.Count != 2;
        });

        var result = await _routeService.DeleteRegistrationAsync("site_1");

        Assert.False(result.IsSuccess);
        Assert.Equal("Database delete failed: db down", result.Error);
        // Primero se publica el host sin la ruta y, al fallar el borrado, otra vez con las dos.
        Assert.Equal([1, 2], publishedUpstreams);
    }

    [Fact]
    public async Task RestoreAll_CaddyFailure_ReturnsFailureAsync()
    {
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "1", Host = "h1", Port = 1 }]);
        _caddyServiceMock.Setup(c => c.LoadConfigAsync(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(false);

        var result = await _routeService.RestoreAllAsync();

        Assert.False(result.IsSuccess);
        Assert.Equal("Failed to restore routes to Caddy.", result.Error);
    }

    private void SetupHostWithTwoRoutes()
    {
        var route = new RouteEntity { Id = "site_1", Host = "anacafe.com", Port = 80, Target = "10.0.0.1" };
        var sibling = new RouteEntity { Id = "site_2", Host = "anacafe.com", Port = 80, Target = "10.0.0.2" };
        _repositoryMock.Setup(r => r.GetByIdAsync("site_1")).ReturnsAsync(route);
        _repositoryMock.Setup(r => r.GetAllByHostAsync("anacafe.com")).ReturnsAsync([route, sibling]);
    }

    private void AssertNothingWritten()
    {
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<RouteEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.DeleteAsync(It.IsAny<string>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Never);
        _caddyServiceMock.Verify(c => c.CreateRouteAsync(It.IsAny<CaddyRoute>()), Times.Never);
        _caddyServiceMock.Verify(c => c.DeleteRouteAsync(It.IsAny<string>()), Times.Never);
    }
}

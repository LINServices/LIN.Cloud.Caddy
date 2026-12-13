using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos.Caddy;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using LIN.Cloud.Caddy.Services.Services;
using Moq;

namespace LIN.Cloud.Caddy.Test;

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
    public async Task CreateRegistration_Successful_ReturnsSuccess()
    {
        // Preparación
        var id = "test-id";
        var host = "test.domain.com";
        var port = 8080;
        var target = "192.168.1.10";

        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.AddAsync(It.IsAny<RouteEntity>())).Returns(Task.CompletedTask);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);
        _caddyServiceMock.Setup(c => c.CreateRoute(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        // Acción
        var result = await _routeService.CreateRegistration(id, host, port, target);

        // Verificación
        Assert.True(result.success);
        Assert.Equal("Registro completado con éxito.", result.message);
        _repositoryMock.Verify(r => r.AddAsync(It.Is<RouteEntity>(e => e.Id == id && e.Host == host && e.Port == port && e.Target == target)), Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
        _caddyServiceMock.Verify(c => c.CreateRoute(It.Is<CaddyRoute>(r => r.Id == host)), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_ExistingRoute_UpdatesAndReturnsSuccess()
    {
        // Preparación
        var id = "test-id";
        var host = "new.domain.com";
        var port = 9090;
        var target = "10.0.0.5";
        var existingEntity = new RouteEntity { Id = id, Host = "old.domain.com", Port = 8080, Target = "127.0.0.1" };

        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(existingEntity);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);
        _caddyServiceMock.Setup(c => c.CreateRoute(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        // Acción
        var result = await _routeService.CreateRegistration(id, host, port, target);

        // Verificación
        Assert.True(result.success);
        Assert.Equal(host, existingEntity.Host);
        Assert.Equal(port, existingEntity.Port);
        Assert.Equal(target, existingEntity.Target);
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<RouteEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_CaddyFailure_ReturnsFailure()
    {
        // Preparación
        var id = "test-id";
        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync((RouteEntity?)null);
        _caddyServiceMock.Setup(c => c.CreateRoute(It.IsAny<CaddyRoute>())).ReturnsAsync(false);

        // Acción
        var result = await _routeService.CreateRegistration(id, "host", 80, "127.0.0.1");

        // Verificación
        Assert.False(result.success);
        Assert.Equal("Falló la actualización en Caddy; se revirtió el registro en la base de datos.", result.message);
    }

    [Fact]
    public async Task DeleteRegistration_Successful_ReturnsSuccess()
    {
        // Preparación
        var id = "test-id";
        var host = "test.domain.com";
        var entity = new RouteEntity { Id = id, Host = host, IsActive = true };
        _repositoryMock.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(entity);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync([entity]);
        _caddyServiceMock.Setup(c => c.DeleteRoute(host)).ReturnsAsync(true);
        _repositoryMock.Setup(r => r.DeleteAsync(id)).Returns(Task.CompletedTask);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);

        // Acción
        var result = await _routeService.DeleteRegistration(id);

        // Verificación
        Assert.True(result.success);
        // Era la única ruta activa del host: se retira el host completo de Caddy.
        _caddyServiceMock.Verify(c => c.DeleteRoute(host), Times.Once);
        _repositoryMock.Verify(r => r.DeleteAsync(id), Times.Once);
    }

    [Fact]
    public async Task RestoreAll_CallsLoadConfig()
    {
        // Preparación
        var entities = new List<RouteEntity>
        {
            new() { Id = "1", Host = "h1", Port = 1 },
            new() { Id = "2", Host = "h2", Port = 2 }
        };
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(entities);
        _caddyServiceMock.Setup(c => c.LoadConfig(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(true);

        // Acción
        var result = await _routeService.RestoreAll();

        // Verificación
        Assert.True(result.success);
        Assert.Equal(2, result.count);
        _caddyServiceMock.Verify(c => c.LoadConfig(It.Is<List<CaddyRoute>>(l => l.Count == 2), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Once);
    }
    [Fact]
    public async Task GetCaddyVersion_CallsCaddyService()
    {
        // Preparación
        var expectedVersion = "v2.8.4";
        _caddyServiceMock.Setup(c => c.GetVersion()).ReturnsAsync(expectedVersion);

        // Acción
        var result = await _routeService.GetCaddyVersion();

        // Verificación
        Assert.Equal(expectedVersion, result);
        _caddyServiceMock.Verify(c => c.GetVersion(), Times.Once);
    }

    // ---------------------------------------------------------------------
    // Guardia de dueño (D17)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task CreateRegistration_HostOwnedByOtherOwner_ReturnsHostOwnedByOther()
    {
        // Preparación
        var host = "anacafe.com";
        var other = new RouteEntity { Id = "custom_10_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_11_1")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync(new List<RouteEntity> { other });

        // Acción
        var result = await _routeService.CreateRegistration("custom_11_1", host, 80, "10.0.0.2", owner: "res:11");

        // Verificación
        Assert.False(result.success);
        Assert.Equal("host_owned_by_other", result.message);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_SameOwnerOtherId_JoinsUpstreams()
    {
        // Preparación
        var host = "anacafe.com";
        var other = new RouteEntity { Id = "custom_10_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_2")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync(new List<RouteEntity> { other });
        _caddyServiceMock.Setup(c => c.CreateRoute(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        // Acción
        var result = await _routeService.CreateRegistration("custom_10_2", host, 8080, "10.0.0.2", owner: "res:10");

        // Verificación
        Assert.True(result.success);
        _repositoryMock.Verify(r => r.AddAsync(It.Is<RouteEntity>(e => e.Id == "custom_10_2" && e.Owner == "res:10")), Times.Once);
        _caddyServiceMock.Verify(c => c.CreateRoute(It.Is<CaddyRoute>(r =>
            r.Id == host &&
            r.Handle[1].Upstreams!.Count == 2 &&
            r.Handle[1].Upstreams!.Any(u => u.Dial == "10.0.0.1:80") &&
            r.Handle[1].Upstreams!.Any(u => u.Dial == "10.0.0.2:8080"))), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_PlatformRouteWithoutOwner_RejectsOwnedRoute()
    {
        // Preparación
        var host = "app.linapps.xyz";
        var platform = new RouteEntity { Id = "app_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = null };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync(new List<RouteEntity> { platform });

        // Acción
        var result = await _routeService.CreateRegistration("custom_10_1", host, 80, "10.0.0.2", owner: "res:10");

        // Verificación
        Assert.False(result.success);
        Assert.Equal("host_owned_by_other", result.message);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_ReRegisterSameIdSameOwner_UpdatesRow()
    {
        // Preparación
        var host = "anacafe.com";
        var existing = new RouteEntity { Id = "custom_10_1", Host = host, Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync(existing);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync(new List<RouteEntity> { existing });
        _caddyServiceMock.Setup(c => c.CreateRoute(It.IsAny<CaddyRoute>())).ReturnsAsync(true);

        // Acción
        var result = await _routeService.CreateRegistration("custom_10_1", host, 9090, "10.0.0.9", owner: "res:10");

        // Verificación
        Assert.True(result.success);
        Assert.Equal(9090, existing.Port);
        Assert.Equal("10.0.0.9", existing.Target);
        Assert.Equal("res:10", existing.Owner);
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<RouteEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
        _caddyServiceMock.Verify(c => c.CreateRoute(It.Is<CaddyRoute>(r =>
            r.Handle[1].Upstreams!.Count == 1 && r.Handle[1].Upstreams![0].Dial == "10.0.0.9:9090")), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_CustomIdWithoutOwner_ReturnsOwnerRequired()
    {
        // Acción
        var result = await _routeService.CreateRegistration("custom_5_9", "anacafe.com", 80, "10.0.0.1");

        // Verificación
        Assert.False(result.success);
        Assert.Equal("owner_required", result.message);
        _repositoryMock.Verify(r => r.GetByIdAsync(It.IsAny<string>()), Times.Never);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_UpsertWithoutOwnerOverOwnedRow_KeepsOwner()
    {
        // Preparación
        var existing = new RouteEntity { Id = "site_1", Host = "anacafe.com", Port = 80, Target = "10.0.0.1", Owner = "res:10" };
        _repositoryMock.Setup(r => r.GetByIdAsync("site_1")).ReturnsAsync(existing);

        // Acción
        var result = await _routeService.CreateRegistration("site_1", "anacafe.com", 8080, "10.0.0.2");

        // Verificación
        Assert.False(result.success);
        Assert.Equal("owner_required", result.message);
        Assert.Equal("res:10", existing.Owner);
        Assert.Equal(80, existing.Port);
        Assert.Equal("10.0.0.1", existing.Target);
        AssertNothingWritten();
    }

    [Fact]
    public async Task CreateRegistration_CaddyFailureOnNewRow_DeletesRow()
    {
        // Preparación
        var host = "anacafe.com";
        _repositoryMock.Setup(r => r.GetByIdAsync("custom_10_1")).ReturnsAsync((RouteEntity?)null);
        _repositoryMock.Setup(r => r.GetAllByHostAsync(host)).ReturnsAsync(new List<RouteEntity>());
        _caddyServiceMock.Setup(c => c.CreateRoute(It.IsAny<CaddyRoute>())).ReturnsAsync(false);

        // Acción
        var result = await _routeService.CreateRegistration("custom_10_1", host, 80, "10.0.0.1", owner: "res:10");

        // Verificación
        Assert.False(result.success);
        _repositoryMock.Verify(r => r.AddAsync(It.Is<RouteEntity>(e => e.Id == "custom_10_1")), Times.Once);
        _repositoryMock.Verify(r => r.DeleteAsync("custom_10_1"), Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Exactly(2));
    }

    /// <summary>
    /// Comprueba que no se escribió nada en la base de datos ni en Caddy.
    /// </summary>
    private void AssertNothingWritten()
    {
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<RouteEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.DeleteAsync(It.IsAny<string>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Never);
        _caddyServiceMock.Verify(c => c.CreateRoute(It.IsAny<CaddyRoute>()), Times.Never);
        _caddyServiceMock.Verify(c => c.DeleteRoute(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task RestoreAll_WithPolicies_PassesPoliciesToLoadConfig()
    {
        // Preparación
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([new RouteEntity { Id = "1", Host = "h1", Port = 1 }]);
        List<CertificatePolicyEntity> policies = [new() { Id = "ind_1", SubjectsJson = "[\"pg1.miapp.com\"]" }];
        _policyRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(policies);
        _caddyServiceMock.Setup(c => c.LoadConfig(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>())).ReturnsAsync(true);

        // Acción
        var result = await _routeService.RestoreAll();

        // Verificación
        Assert.True(result.success);
        _caddyServiceMock.Verify(c => c.LoadConfig(It.IsAny<List<CaddyRoute>>(), policies), Times.Once);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task RestoreAll_NoRoutesWithPolicies_AppliesTls()
    {
        // Preparación
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);
        List<CertificatePolicyEntity> policies = [new() { Id = "ind_1", SubjectsJson = "[\"pg1.miapp.com\"]" }];
        _policyRepositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(policies);
        _caddyServiceMock.Setup(c => c.ApplyTlsAsync(policies)).ReturnsAsync(true);

        // Acción
        var result = await _routeService.RestoreAll();

        // Verificación
        Assert.True(result.success);
        Assert.Equal(0, result.count);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(policies), Times.Once);
        _caddyServiceMock.Verify(c => c.LoadConfig(It.IsAny<List<CaddyRoute>>(), It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }

    [Fact]
    public async Task RestoreAll_NoRoutesNoPolicies_DoesNotTouchCaddy()
    {
        // Preparación
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync([]);

        // Acción
        var result = await _routeService.RestoreAll();

        // Verificación
        Assert.True(result.success);
        _caddyServiceMock.Verify(c => c.ApplyTlsAsync(It.IsAny<IReadOnlyList<CertificatePolicyEntity>>()), Times.Never);
    }
}

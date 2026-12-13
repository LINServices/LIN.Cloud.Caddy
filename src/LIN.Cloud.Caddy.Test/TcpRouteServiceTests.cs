using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos.Caddy;
using LIN.Cloud.Caddy.Services.Services;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test;

public class TcpRouteServiceTests
{
    private readonly Mock<ITcpRouteRepository> _repositoryMock = new();
    private readonly Mock<ICaddyService> _caddyServiceMock = new();
    private readonly List<TcpRouteEntity> _rows = [];
    private readonly List<string> _certificateHosts = [];
    private readonly TcpRouteService _service;

    public TcpRouteServiceTests()
    {
        _repositoryMock.Setup(r => r.GetAllByListenPortAsync(It.IsAny<int>())).ReturnsAsync((int port) => _rows.Where(e => e.ListenPort == port).ToList());
        _repositoryMock.Setup(r => r.GetByIdAsync(It.IsAny<string>())).ReturnsAsync((string id) => _rows.FirstOrDefault(e => e.Id == id));
        _repositoryMock.Setup(r => r.AddAsync(It.IsAny<TcpRouteEntity>())).Callback((TcpRouteEntity e) => _rows.Add(e)).Returns(Task.CompletedTask);
        _caddyServiceMock.Setup(c => c.EnsureCertificateHosts(It.IsAny<IEnumerable<string>>())).Callback((IEnumerable<string> hosts) => _certificateHosts.AddRange(hosts)).ReturnsAsync(true);
        _caddyServiceMock.Setup(c => c.UpsertTcpServer(It.IsAny<string>(), It.IsAny<CaddyTcpServer>())).ReturnsAsync(true);
        _service = new TcpRouteService(_repositoryMock.Object, _caddyServiceMock.Object);
    }

    [Fact]
    public async Task SyncPort_ManagedCertificate_NotAddedToPolicy0()
    {
        // Acción
        var (success, _) = await _service.CreateRegistration("sni_1", 5432, "pg1.miapp.com", 5432, "10.0.0.5", "postgres", terminateTls: true, managedCertificate: true);

        // Verificación
        Assert.True(success);
        Assert.True(Assert.Single(_rows).ManagedCertificate);
        Assert.Empty(_certificateHosts);
        _caddyServiceMock.Verify(c => c.UpsertTcpServer("tcp-5432", It.IsAny<CaddyTcpServer>()), Times.Once);
    }

    [Fact]
    public async Task SyncPort_PlatformCertificate_AddedToPolicy0()
    {
        // Acción
        var (success, _) = await _service.CreateRegistration("db_1", 5432, "db1.postgres.linsites.qzz.io", 5432, "10.0.0.5", "postgres", terminateTls: true);

        // Verificación
        Assert.True(success);
        Assert.False(Assert.Single(_rows).ManagedCertificate);
        Assert.Equal(["db1.postgres.linsites.qzz.io"], _certificateHosts);
    }

    [Fact]
    public async Task CreateRegistration_ExistingRow_UpdatesManagedCertificate()
    {
        // Preparación
        _rows.Add(new TcpRouteEntity { Id = "sni_1", ListenPort = 5432, Host = "pg1.miapp.com", TerminateTls = true, Port = 5432, Target = "10.0.0.5", Protocol = "postgres" });

        // Acción
        var (success, _) = await _service.CreateRegistration("sni_1", 5432, "pg1.miapp.com", 5432, "10.0.0.5", "postgres", terminateTls: true, managedCertificate: true);

        // Verificación
        Assert.True(success);
        Assert.True(Assert.Single(_rows).ManagedCertificate);
        Assert.Empty(_certificateHosts);
    }
}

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

    [Fact]
    public async Task SyncPort_SqlServer_TlsHandlerWithTdsAlpnThenProxyV2()
    {
        // Preparación
        CaddyTcpServer? server = null;
        _caddyServiceMock.Setup(c => c.UpsertTcpServer("tcp-1433", It.IsAny<CaddyTcpServer>())).Callback((string _, CaddyTcpServer s) => server = s).ReturnsAsync(true);

        // Acción
        var (success, _) = await _service.CreateRegistration("db_7", 1433, "ventas.sqlserver.linsites.qzz.io", 31433, "10.0.0.7", "sqlserver", terminateTls: true);

        // Verificación
        Assert.True(success);
        Assert.NotNull(server);
        Assert.Equal([":1433"], server!.Listen);
        var handlers = Assert.Single(server.Routes).Handle;
        Assert.Equal(2, handlers.Count);
        Assert.Equal("tls", handlers[0].Handler);
        Assert.Equal(["tds/8.0"], Assert.Single(handlers[0].ConnectionPolicies!).Alpn);
        Assert.Equal("proxy", handlers[1].Handler);
        Assert.Equal("v2", handlers[1].ProxyProtocol);
        Assert.Equal(["10.0.0.7:31433"], Assert.Single(handlers[1].Upstreams!).Dial);
        Assert.Equal(["ventas.sqlserver.linsites.qzz.io"], _certificateHosts);
    }

    [Fact]
    public async Task SyncPort_Postgres_KeepsPostgresqlAlpn()
    {
        // Preparación
        CaddyTcpServer? server = null;
        _caddyServiceMock.Setup(c => c.UpsertTcpServer("tcp-5432", It.IsAny<CaddyTcpServer>())).Callback((string _, CaddyTcpServer s) => server = s).ReturnsAsync(true);

        // Acción
        await _service.CreateRegistration("db_1", 5432, "db1.postgres.linsites.qzz.io", 5432, "10.0.0.5", "postgres", terminateTls: true);

        // Verificación
        var handlers = Assert.Single(server!.Routes).Handle;
        Assert.Equal("tls", handlers[0].Handler);
        Assert.Equal(["postgresql"], Assert.Single(handlers[0].ConnectionPolicies!).Alpn);
    }

    [Fact]
    public async Task SyncPort_MySql_NoTlsHandler()
    {
        // Preparación
        CaddyTcpServer? server = null;
        _caddyServiceMock.Setup(c => c.UpsertTcpServer("tcp-3306", It.IsAny<CaddyTcpServer>())).Callback((string _, CaddyTcpServer s) => server = s).ReturnsAsync(true);

        // Acción
        await _service.CreateRegistration("db_2", 3306, "db2.mysql.linsites.qzz.io", 3306, "10.0.0.6", "mysql", terminateTls: true);

        // Verificación
        // La ruta 0 es mysql_greet (sin matcher); la ruta del host es la siguiente.
        Assert.Equal(2, server!.Routes.Count);
        Assert.Equal("mysql_greet", Assert.Single(server.Routes[0].Handle).Handler);
        var handlers = server.Routes[1].Handle;
        Assert.DoesNotContain(handlers, h => h.Handler == "tls");
        Assert.Equal("mysql_proxy", Assert.Single(handlers).Handler);
    }
}

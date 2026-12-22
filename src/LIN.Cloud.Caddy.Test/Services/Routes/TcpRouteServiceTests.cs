using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using LIN.Cloud.Caddy.Services.Services.Routes.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test.Services.Routes;

public class TcpRouteServiceTests
{
    private readonly Mock<ITcpRouteRepository> _repositoryMock = new();
    private readonly Mock<ICaddyService> _caddyServiceMock = new();
    private readonly List<TcpRouteEntity> _rows = [];
    private readonly List<string> _certificateHosts = [];
    private readonly TcpRouteService _service;

    public TcpRouteServiceTests()
    {
        _repositoryMock.Setup(r => r.GetAllByListenPortAsync(It.IsAny<int>())).ReturnsAsync((int p) => _rows.Where(e => e.ListenPort == p).ToList());
        _repositoryMock.Setup(r => r.GetByIdAsync(It.IsAny<string>())).ReturnsAsync((string i) => _rows.FirstOrDefault(e => e.Id == i));
        _repositoryMock.Setup(r => r.AddAsync(It.IsAny<TcpRouteEntity>())).Callback((TcpRouteEntity e) => _rows.Add(e)).Returns(Task.CompletedTask);
        _caddyServiceMock.Setup(c => c.EnsureCertificateHostsAsync(It.IsAny<IEnumerable<string>>())).Callback((IEnumerable<string> h) => _certificateHosts.AddRange(h)).ReturnsAsync(true);
        _caddyServiceMock.Setup(c => c.UpsertTcpServerAsync(It.IsAny<string>(), It.IsAny<CaddyTcpServer>())).ReturnsAsync(true);
        _service = new TcpRouteService(_repositoryMock.Object, _caddyServiceMock.Object);
    }

    [Fact]
    public async Task SyncPort_ManagedCertificate_NotAddedToPolicy0Async()
    {
        var result = await _service.CreateRegistrationAsync("sni_1", 5432, "pg1.miapp.com", 5432, "10.0.0.5", "postgres", terminateTls: true, managedCertificate: true);

        Assert.True(result.IsSuccess);
        Assert.True(Assert.Single(_rows).ManagedCertificate);
        Assert.Empty(_certificateHosts);
        _caddyServiceMock.Verify(c => c.UpsertTcpServerAsync("tcp-5432", It.IsAny<CaddyTcpServer>()), Times.Once);
    }

    [Fact]
    public async Task SyncPort_PlatformCertificate_AddedToPolicy0Async()
    {
        var result = await _service.CreateRegistrationAsync("db_1", 5432, "db1.postgres.linsites.qzz.io", 5432, "10.0.0.5", "postgres", terminateTls: true);

        Assert.True(result.IsSuccess);
        Assert.False(Assert.Single(_rows).ManagedCertificate);
        Assert.Equal(["db1.postgres.linsites.qzz.io"], _certificateHosts);
    }

    [Fact]
    public async Task CreateRegistration_NullHost_SavedAsEmptyAsync()
    {
        var result = await _service.CreateRegistrationAsync("db_1", 5432, null, 5432, "10.0.0.5", "tcp");

        Assert.True(result.IsSuccess);
        Assert.Equal("", Assert.Single(_rows).Host);
    }

    [Fact]
    public async Task CreateRegistration_ExistingRow_UpdatesManagedCertificateAsync()
    {
        _rows.Add(new TcpRouteEntity { Id = "sni_1", ListenPort = 5432, Host = "pg1.miapp.com", TerminateTls = true, Port = 5432, Target = "10.0.0.5", Protocol = "postgres" });

        var result = await _service.CreateRegistrationAsync("sni_1", 5432, "pg1.miapp.com", 5432, "10.0.0.5", "postgres", terminateTls: true, managedCertificate: true);

        Assert.True(result.IsSuccess);
        Assert.True(Assert.Single(_rows).ManagedCertificate);
        Assert.Empty(_certificateHosts);
    }

    [Fact]
    public async Task SyncPort_SqlServer_TlsHandlerWithTdsAlpnThenProxyV2Async()
    {
        CaddyTcpServer? server = null;
        _caddyServiceMock.Setup(c => c.UpsertTcpServerAsync("tcp-1433", It.IsAny<CaddyTcpServer>())).Callback((string _, CaddyTcpServer s) => server = s).ReturnsAsync(true);

        var result = await _service.CreateRegistrationAsync("db_7", 1433, "ventas.sqlserver.linsites.qzz.io", 31433, "10.0.0.7", "sqlserver", terminateTls: true);

        Assert.True(result.IsSuccess);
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
    public async Task SyncPort_Postgres_KeepsPostgresqlAlpnAsync()
    {
        CaddyTcpServer? server = null;
        _caddyServiceMock.Setup(c => c.UpsertTcpServerAsync("tcp-5432", It.IsAny<CaddyTcpServer>())).Callback((string _, CaddyTcpServer s) => server = s).ReturnsAsync(true);

        await _service.CreateRegistrationAsync("db_1", 5432, "db1.postgres.linsites.qzz.io", 5432, "10.0.0.5", "postgres", terminateTls: true);

        var handlers = Assert.Single(server!.Routes).Handle;
        Assert.Equal("tls", handlers[0].Handler);
        Assert.Equal(["postgresql"], Assert.Single(handlers[0].ConnectionPolicies!).Alpn);
    }

    [Fact]
    public async Task SyncPort_MySql_NoTlsHandlerAsync()
    {
        CaddyTcpServer? server = null;
        _caddyServiceMock.Setup(c => c.UpsertTcpServerAsync("tcp-3306", It.IsAny<CaddyTcpServer>())).Callback((string _, CaddyTcpServer s) => server = s).ReturnsAsync(true);

        await _service.CreateRegistrationAsync("db_2", 3306, "db2.mysql.linsites.qzz.io", 3306, "10.0.0.6", "mysql", terminateTls: true);

        // La ruta 0 es mysql_greet (sin matcher); la ruta del host es la siguiente.
        Assert.Equal(2, server!.Routes.Count);
        Assert.Equal("mysql_greet", Assert.Single(server.Routes[0].Handle).Handler);
        var handlers = server.Routes[1].Handle;
        Assert.DoesNotContain(handlers, h => h.Handler == "tls");
        Assert.Equal("mysql_proxy", Assert.Single(handlers).Handler);
    }

    [Theory]
    [InlineData(0, 5432, "pg1.miapp.com", "Ports must be between 1 and 65535.")]
    [InlineData(5432, 65536, "pg1.miapp.com", "Ports must be between 1 and 65535.")]
    [InlineData(443, 5432, "pg1.miapp.com", "Port 443 is reserved by Caddy.")]
    [InlineData(5432, 5432, "  ", "TerminateTls requires a host to issue the certificate.")]
    [InlineData(5432, 5432, "*.miapp.com", "The host cannot contain wildcards.")]
    public async Task CreateRegistration_InvalidValues_ReturnsFailureAsync(int listenPort, int port, string host, string expectedError)
    {
        var result = await _service.CreateRegistrationAsync("db_1", listenPort, host, port, "10.0.0.5", "postgres", terminateTls: true);

        Assert.False(result.IsSuccess);
        Assert.Equal(expectedError, result.Error);
        Assert.Empty(_rows);
        _caddyServiceMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("", "Port 5432 is already in use without a host by registration 'db_1'.")]
    [InlineData("pg1.miapp.com", "Port 5432 is already in use for host 'pg1.miapp.com' by registration 'db_1'.")]
    public async Task CreateRegistration_PortInUse_ReturnsFailureAsync(string host, string expectedError)
    {
        _rows.Add(new TcpRouteEntity { Id = "db_1", ListenPort = 5432, Host = host, Port = 5432 });

        var result = await _service.CreateRegistrationAsync("db_2", 5432, host, 5432, "10.0.0.5", "postgres");

        Assert.False(result.IsSuccess);
        Assert.Equal(expectedError, result.Error);
        Assert.Single(_rows);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Never);
        _caddyServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateRegistration_PortChanged_SyncsBothPortsAsync()
    {
        _rows.Add(new TcpRouteEntity { Id = "db_1", ListenPort = 5432, Host = "", Port = 5432 });
        _caddyServiceMock.Setup(c => c.DeleteTcpServerAsync("tcp-5432")).ReturnsAsync(true);

        var result = await _service.CreateRegistrationAsync("db_1", 5433, "", 5432, "10.0.0.5", "postgres");

        Assert.True(result.IsSuccess);
        Assert.Equal("TCP registration completed successfully.", result.Value);
        Assert.Equal(5433, Assert.Single(_rows).ListenPort);
        _caddyServiceMock.Verify(c => c.UpsertTcpServerAsync("tcp-5433", It.IsAny<CaddyTcpServer>()), Times.Once);
        _caddyServiceMock.Verify(c => c.DeleteTcpServerAsync("tcp-5432"), Times.Once);
    }

    [Fact]
    public async Task CreateRegistration_SaveFailure_DoesNotTouchCaddyAsync()
    {
        _repositoryMock.Setup(r => r.SaveChangesAsync()).ThrowsAsync(new TimeoutException("db down"));

        var result = await _service.CreateRegistrationAsync("db_1", 5432, "", 5432, "10.0.0.5", "postgres");

        Assert.False(result.IsSuccess);
        Assert.Equal("Database save failed: db down", result.Error);
        _caddyServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateRegistration_CaddyFailure_KeepsRowAsync()
    {
        _caddyServiceMock.Setup(c => c.UpsertTcpServerAsync("tcp-5432", It.IsAny<CaddyTcpServer>())).ReturnsAsync(false);

        var result = await _service.CreateRegistrationAsync("db_1", 5432, "", 5432, "10.0.0.5", "postgres");

        Assert.False(result.IsSuccess);
        Assert.Equal("Saved to the database, but the Caddy update failed.", result.Error);
        Assert.Single(_rows);
        _repositoryMock.Verify(r => r.DeleteAsync(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreAll_ReportsCaddyOutcomeAsync(bool caddyAccepts)
    {
        _rows.Add(new TcpRouteEntity { Id = "db_1", ListenPort = 5432, Port = 5432 });
        _rows.Add(new TcpRouteEntity { Id = "db_2", ListenPort = 5433, Port = 5432, IsActive = false });
        _repositoryMock.Setup(r => r.GetAllAsync()).ReturnsAsync(_rows);
        _caddyServiceMock.Setup(c => c.ReplaceTcpServersAsync(It.IsAny<Dictionary<string, CaddyTcpServer>>())).ReturnsAsync(caddyAccepts);

        var result = await _service.RestoreAllAsync();

        Assert.Equal(caddyAccepts, result.IsSuccess);
        Assert.Equal(caddyAccepts ? 1 : 0, result.Value);
        Assert.Equal(caddyAccepts ? null : "Failed to restore TCP servers to Caddy.", result.Error);
    }
}

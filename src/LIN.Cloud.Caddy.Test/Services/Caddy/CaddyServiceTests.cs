using System.Net;
using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Services.Services.Caddy.Implementations;
using Microsoft.Extensions.Configuration;
using Moq;
using Moq.Protected;

namespace LIN.Cloud.Caddy.Test.Services.Caddy;

public class CaddyServiceTests
{
    private readonly Mock<HttpMessageHandler> _handlerMock = new();
    private readonly CaddyService _caddyService;

    public CaddyServiceTests()
    {
        var configurationMock = new Mock<IConfiguration>();
        configurationMock.Setup(c => c["Caddy:AdminBaseUrl"]).Returns("http://localhost:2019");
        _caddyService = new CaddyService(new HttpClient(_handlerMock.Object), configurationMock.Object);
    }

    [Fact]
    public async Task CreateRoute_Success_ReturnsTrueAsync()
    {
        // GET de las rutas vigentes devuelve una lista vacía; el PATCH posterior responde 200.
        RespondOk("[]");

        var result = await _caddyService.CreateRouteAsync(new CaddyRoute { Id = "test-route" });

        Assert.True(result);
    }

    [Fact]
    public async Task DeleteRoute_Success_ReturnsTrueAsync()
    {
        // GET de las rutas vigentes devuelve una lista vacía; el PATCH posterior responde 200.
        RespondOk("[]");

        var result = await _caddyService.DeleteRouteAsync("test.linapps.xyz");

        Assert.True(result);
    }

    [Fact]
    public async Task LoadConfig_Success_ReturnsTrueAsync()
    {
        // Cuerpo vacío: ni el app layer4 ni la app tls vigentes se pueden leer y la carga continúa.
        RespondOk(string.Empty);

        var result = await _caddyService.LoadConfigAsync([new CaddyRoute { Id = "1" }], []);

        Assert.True(result);
    }

    [Fact]
    public async Task GetVersion_Success_ReturnsVersionStringAsync()
    {
        RespondOk("v2.8.4");

        var version = await _caddyService.GetVersionAsync();

        Assert.Equal("v2.8.4", version);
    }

    private void RespondOk(string body)
    {
        _handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}

using LIN.Cloud.Caddy.Services.Options;
using LIN.Cloud.Caddy.Services.Services.ApiKeys;
using LIN.Cloud.Caddy.Services.Services.ApiKeys.Implementations;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using LIN.Cloud.Caddy.Services.Services.Caddy.Implementations;
using LIN.Cloud.Caddy.Services.Services.Certificates;
using LIN.Cloud.Caddy.Services.Services.Certificates.Implementations;
using LIN.Cloud.Caddy.Services.Services.Routes;
using LIN.Cloud.Caddy.Services.Services.Routes.Implementations;
using LIN.Cloud.Caddy.Services.Services.Telemetry;
using LIN.Cloud.Caddy.Services.Services.Telemetry.Implementations;
using Microsoft.Extensions.DependencyInjection;

namespace LIN.Cloud.Caddy.Services.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddServices(this IServiceCollection services)
    {
        services.AddHttpClient<ICaddyService, CaddyService>();
        services.AddScoped<IRouteService, RouteService>();
        services.AddScoped<ITcpRouteService, TcpRouteService>();
        services.AddScoped<ICertificatePolicyService, CertificatePolicyService>();
        services.AddSingleton<ICertificateStorageReader, CertificateStorageReader>();
        services.AddScoped<IApiKeyService, ApiKeyService>();
        services.AddScoped<ITelemetryService, TelemetryService>();
        services.AddOptions<GeoIpOptions>().BindConfiguration("GeoIp");
        services.AddSingleton<IGeoLocator, GeoIpLocator>();

        return services;
    }
}

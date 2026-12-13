using LIN.Cloud.Caddy.Services.Services;
using LIN.Cloud.Caddy.Services.Services.Implementations;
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

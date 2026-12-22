using LIN.Cloud.Caddy.Presentation.Background;

namespace LIN.Cloud.Caddy.Presentation.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPresentation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddControllers();
        services.AddOpenApi();
        services.AddSwaggerConfiguration();
        services.AddAuthConfiguration(configuration);

        // Un fallo no previsto en una tarea de telemetría no debe detener la API.
        services.Configure<HostOptions>(options => options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
        services.AddHostedService<TelemetryRetentionService>();
        services.AddHostedService<RequestLogPathBackfillService>();
        services.AddHostedService<RequestLogGeoBackfillService>();

        return services;
    }
}

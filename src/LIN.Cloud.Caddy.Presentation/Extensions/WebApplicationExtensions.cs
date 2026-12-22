using LIN.Cloud.Caddy.Persistence.Extensions;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using LIN.Cloud.Caddy.Services.Services.Routes;
using LIN.Cloud.Caddy.Services.Services.Telemetry;

namespace LIN.Cloud.Caddy.Presentation.Extensions;

public static class WebApplicationExtensions
{
    public static async Task InitializeAsync(this WebApplication app)
    {
        // Crea o actualiza el esquema y registra la API Key inicial si aún no hay ninguna.
        var defaultKey = app.Configuration["Authentication:DefaultApiKey"] ?? "default-pro-key-2025";
        await app.Services.InitializePersistenceAsync(defaultKey);

        // Abre la base GeoIP al arrancar para que una base ausente o dañada se avise en el log de inicio.
        _ = app.Services.GetRequiredService<IGeoLocator>().IsAvailable;

        await RestoreCaddyAsync(app.Services);
    }

    // Los resultados se ignoran: la API debe arrancar aunque Caddy no responda.
    private static async Task RestoreCaddyAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IRouteService>().RestoreAllAsync();
        await scope.ServiceProvider.GetRequiredService<ITcpRouteService>().RestoreAllAsync();

        // El restore solo hace /load si hay rutas; esto deja el log de accesos activo en todo caso.
        await scope.ServiceProvider.GetRequiredService<ICaddyService>().EnsureAccessLoggingAsync();
    }
}

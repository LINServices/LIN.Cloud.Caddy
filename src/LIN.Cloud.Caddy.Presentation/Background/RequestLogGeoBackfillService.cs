using LIN.Cloud.Caddy.Services.Services.Telemetry;

namespace LIN.Cloud.Caddy.Presentation.Background;

// Calcula la ubicación de las solicitudes registradas antes de existir la columna Country.
internal class RequestLogGeoBackfillService(IServiceScopeFactory scopeFactory, IGeoLocator geoLocator, ILogger<RequestLogGeoBackfillService> logger) : RequestLogBackfillService(scopeFactory, logger)
{
    protected override string Subject => "Location";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Sin base no se distingue "sin ubicación" (ZZ) de "no sé": las filas quedan en NULL hasta el próximo arranque con base.
        if (!geoLocator.IsAvailable)
        {
            Logger.LogInformation("Location backfill skipped: GeoIP database not available");
            return;
        }

        await base.ExecuteAsync(stoppingToken);
    }

    protected override async Task<int> BackfillBatchAsync(ITelemetryService telemetryService, CancellationToken stoppingToken)
    {
        return await telemetryService.BackfillLocationsAsync(BatchSize, stoppingToken);
    }
}

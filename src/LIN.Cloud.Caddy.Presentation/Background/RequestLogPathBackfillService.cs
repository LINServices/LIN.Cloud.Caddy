using LIN.Cloud.Caddy.Services.Services.Telemetry;

namespace LIN.Cloud.Caddy.Presentation.Background;

// Calcula la ruta de las solicitudes registradas antes de existir la columna Path.
internal class RequestLogPathBackfillService(IServiceScopeFactory scopeFactory, ILogger<RequestLogPathBackfillService> logger) : RequestLogBackfillService(scopeFactory, logger)
{
    protected override string Subject => "Path";

    protected override async Task<int> BackfillBatchAsync(ITelemetryService telemetryService, CancellationToken stoppingToken)
    {
        return await telemetryService.BackfillPathsAsync(BatchSize, stoppingToken);
    }
}

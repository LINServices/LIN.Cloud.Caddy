using LIN.Cloud.Caddy.Services.Interfaces;

namespace LIN.Cloud.Caddy.Background;

/// <summary>
/// Elimina periódicamente la telemetría más antigua que Telemetry:RetentionDays (por defecto 30).
/// </summary>
public class TelemetryRetentionService(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<TelemetryRetentionService> logger) : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = configuration.GetValue("Telemetry:RetentionDays", 30);
        if (retentionDays <= 0)
            return;

        using var timer = new PeriodicTimer(Period);
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var telemetry = scope.ServiceProvider.GetRequiredService<ITelemetryService>();
                var deleted = await telemetry.PurgeOld(retentionDays, stoppingToken);
                if (deleted > 0)
                    logger.LogInformation("Telemetría: {Deleted} registros con más de {Days} días eliminados.", deleted, retentionDays);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Telemetría: error al aplicar la retención.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

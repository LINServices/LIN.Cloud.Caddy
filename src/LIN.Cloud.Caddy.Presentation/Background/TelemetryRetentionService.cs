using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Services.Services.Telemetry;

namespace LIN.Cloud.Caddy.Presentation.Background;

// Elimina periódicamente la telemetría más antigua que Telemetry:RetentionDays; un valor de 0 o menos la conserva siempre.
internal class TelemetryRetentionService(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<TelemetryRetentionService> logger) : BackgroundService
{
    private const int DefaultRetentionDays = 30;

    private static readonly TimeSpan Period = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = configuration.GetValue("Telemetry:RetentionDays", DefaultRetentionDays);
        if (retentionDays <= 0)
            return;

        using var timer = new PeriodicTimer(Period);
        do
            await TryPurgeAsync(retentionDays, stoppingToken);
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    // Un fallo de la base de datos se registra y se reintenta en el siguiente ciclo.
    private async Task TryPurgeAsync(int retentionDays, CancellationToken stoppingToken)
    {
        try
        {
            await PurgeAsync(retentionDays, stoppingToken);
        }
        catch (Exception ex) when (ex.IsDatabaseFailure() && !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not apply the telemetry retention");
        }
    }

    private async Task PurgeAsync(int retentionDays, CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var telemetryService = scope.ServiceProvider.GetRequiredService<ITelemetryService>();

        var deleted = await telemetryService.PurgeOldAsync(retentionDays, stoppingToken);
        if (deleted > 0)
            logger.LogInformation("Telemetry retention: {Count} records older than {Days} days deleted", deleted, retentionDays);
    }
}

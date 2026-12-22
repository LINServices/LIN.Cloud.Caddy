using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Services.Services.Telemetry;

namespace LIN.Cloud.Caddy.Presentation.Background;

// Rellena por lotes una columna agregada después de existir la tabla de solicitudes. Corre una vez al arrancar.
internal abstract class RequestLogBackfillService(IServiceScopeFactory scopeFactory, ILogger logger) : BackgroundService
{
    protected const int BatchSize = 2000;

    // Pausa entre lotes para no competir con la ingesta.
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    protected ILogger Logger { get; } = logger;

    protected abstract string Subject { get; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var total = await BackfillAsync(stoppingToken);
            Logger.LogInformation("{Subject} backfill completed: {Count} rows", Subject, total);
        }
        catch (Exception ex) when (ex.IsDatabaseFailure() && !stoppingToken.IsCancellationRequested)
        {
            Logger.LogError(ex, "{Subject} backfill failed", Subject);
        }
    }

    // Devuelve cuántas filas se procesaron; 0 termina el relleno.
    protected abstract Task<int> BackfillBatchAsync(ITelemetryService telemetryService, CancellationToken stoppingToken);

    private async Task<long> BackfillAsync(CancellationToken stoppingToken)
    {
        long total = 0;
        while (await BackfillScopedBatchAsync(stoppingToken) is var rows and > 0)
        {
            total += rows;
            await Task.Delay(Pause, stoppingToken);
        }

        return total;
    }

    private async Task<int> BackfillScopedBatchAsync(CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var telemetryService = scope.ServiceProvider.GetRequiredService<ITelemetryService>();
        return await BackfillBatchAsync(telemetryService, stoppingToken);
    }
}

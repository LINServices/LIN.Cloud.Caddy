using LIN.Cloud.Caddy.Services.Services;

namespace LIN.Cloud.Caddy.Background;

// Calcula la ruta de las solicitudes registradas antes de existir la columna Path. Corre una vez al arrancar.
internal class RequestLogPathBackfillService(IServiceScopeFactory scopeFactory, ILogger<RequestLogPathBackfillService> logger) : BackgroundService
{
    private const int BatchSize = 2000;

    // Pausa entre lotes para no competir con la ingesta.
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var total = await BackfillAsync(stoppingToken);
            logger.LogInformation("Relleno de rutas terminado: {Rows} filas", total);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Relleno de rutas: error al calcular la ruta de las solicitudes anteriores.");
        }
    }

    private async Task<long> BackfillAsync(CancellationToken stoppingToken)
    {
        long total = 0;
        while (await BackfillBatchAsync(stoppingToken) is var rows and > 0)
        {
            total += rows;
            await Task.Delay(Pause, stoppingToken);
        }

        return total;
    }

    private async Task<int> BackfillBatchAsync(CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var telemetry = scope.ServiceProvider.GetRequiredService<ITelemetryService>();
        return await telemetry.BackfillPaths(BatchSize, stoppingToken);
    }
}

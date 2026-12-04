using LIN.Cloud.Caddy.Persistence.Dtos;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Services;

namespace LIN.Cloud.Caddy.Background;

// Calcula la ubicación de las solicitudes registradas antes de existir la columna Country. Corre una vez al arrancar.
public sealed class RequestLogGeoBackfillService(IServiceScopeFactory scopeFactory, IGeoLocator geoLocator, ILogger<RequestLogGeoBackfillService> logger) : BackgroundService
{
    private const int BatchSize = 2000;

    // Pausa entre lotes para no competir con la ingesta.
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Sin base no se distingue "sin ubicación" (ZZ) de "no sé": las filas quedan en NULL hasta el próximo arranque con base.
        if (!geoLocator.IsAvailable)
        {
            logger.LogInformation("Relleno de ubicación omitido: base GeoIP no disponible");
            return;
        }

        try
        {
            var total = await BackfillAsync(stoppingToken);
            logger.LogInformation("Relleno de ubicación completado: {Rows} filas", total);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Relleno de ubicación: error al calcular la ubicación de las solicitudes anteriores.");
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
        var repository = scope.ServiceProvider.GetRequiredService<IRequestLogRepository>();

        var pending = await repository.GetWithoutCountryAsync(BatchSize, stoppingToken);
        if (pending.Count == 0)
            return 0;

        var cache = new Dictionary<string, GeoLocation>(StringComparer.Ordinal);
        var items = new List<RequestLogGeo>(pending.Count);
        foreach (var log in pending)
        {
            // Aquí la base está disponible, así que null no debería ocurrir; si ocurre se marca ZZ para no repetir la fila sin fin.
            if (!cache.TryGetValue(log.RemoteIp, out var geo))
            {
                geo = geoLocator.Locate(log.RemoteIp) ?? GeoLocation.Unknown;
                cache[log.RemoteIp] = geo;
            }

            items.Add(new RequestLogGeo { Id = log.Id, Country = geo.Country, Region = geo.Region, City = geo.City });
        }

        // Si no se actualizó nada, devolver 0 evita repetir el mismo lote para siempre.
        return await repository.SetGeoAsync(items, stoppingToken);
    }
}

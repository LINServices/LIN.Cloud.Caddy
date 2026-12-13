using System.Net;
using MaxMind.Db;
using MaxMind.GeoIP2;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

// El lector se crea una sola vez y de forma perezosa; se carga en memoria (FileAccessMode.Memory) para no bloquear el archivo
// y poder reemplazarlo en disco. Si la base no existe o está dañada, queda en null y la geolocalización se desactiva.
internal sealed class GeoIpLocator(IOptions<GeoIpOptions> options, ILogger<GeoIpLocator> logger) : IGeoLocator, IDisposable
{
    private const int MaxNameLength = 128;

    private readonly Lazy<DatabaseReader?> _reader = new(() => OpenReader(options.Value.CityDatabasePath, logger), LazyThreadSafetyMode.ExecutionAndPublication);

    public bool IsAvailable => _reader.Value is not null;

    public GeoLocation? Locate(string? ip)
    {
        var reader = _reader.Value;
        if (reader is null)
            return null;

        if (string.IsNullOrWhiteSpace(ip))
            return GeoLocation.Unknown;

        try
        {
            var text = ip.Trim();
            var slash = text.IndexOf('/');
            if (slash >= 0)
                text = text[..slash];

            if (!IPAddress.TryParse(text, out var address))
                return GeoLocation.Unknown;

            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();

            if (IPAddress.IsLoopback(address))
                return GeoLocation.Unknown;

            // Las IP privadas no están en la base: TryCity devuelve false.
            if (!reader.TryCity(address, out var city) || string.IsNullOrEmpty(city?.Country.IsoCode))
                return GeoLocation.Unknown;

            return new GeoLocation(city.Country.IsoCode.ToUpperInvariant(), Truncate(city.MostSpecificSubdivision.Name), Truncate(city.City.Name));
        }
        // Un fallo del lector afecta solo a esta IP; no se registra la IP en el log.
        catch (Exception exception)
        {
            logger.LogDebug(exception, "GeoIP: no se pudo resolver una IP; se marca sin ubicación");
            return GeoLocation.Unknown;
        }
    }

    public void Dispose()
    {
        if (_reader.IsValueCreated)
            _reader.Value?.Dispose();
    }

    private static DatabaseReader? OpenReader(string? path, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            logger.LogWarning("GeoIP sin ruta configurada; la geolocalización queda desactivada");
            return null;
        }

        // Una ruta relativa se resuelve contra la carpeta de la aplicación (donde el publish deja geoip/), no contra el
        // directorio de trabajo, que depende de cómo se arranque el proceso.
        var fullPath = path;
        try
        {
            fullPath = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
            var reader = new DatabaseReader(fullPath, FileAccessMode.Memory);
            logger.LogInformation("Base GeoIP cargada: {Path} ({BuildDate})", fullPath, reader.Metadata.BuildDate);
            return reader;
        }
        // Cualquier fallo al abrir (archivo o carpeta ausente, base vacía o corrupta, permisos...) desactiva la geolocalización
        // en lugar de propagarse: Lazy cachearía la excepción y rompería el arranque y cada ingesta.
        catch (Exception exception)
        {
            logger.LogWarning(exception, "No se pudo abrir la base GeoIP {Path}; la geolocalización queda desactivada", fullPath);
            return null;
        }
    }

    private static string? Truncate(string? value)
    {
        return value is { Length: > MaxNameLength } ? value[..MaxNameLength] : value;
    }
}

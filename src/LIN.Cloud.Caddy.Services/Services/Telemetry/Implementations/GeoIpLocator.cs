using System.Net;
using System.Reflection;
using LIN.Cloud.Caddy.Models.Dtos.Telemetry;
using LIN.Cloud.Caddy.Services.Options;
using MaxMind.Db;
using MaxMind.GeoIP2;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LIN.Cloud.Caddy.Services.Services.Telemetry.Implementations;

// El lector se crea una sola vez y de forma perezosa; se carga en memoria (FileAccessMode.Memory) para no bloquear el archivo
// y poder reemplazarlo en disco. Si la base no existe o está dañada, queda en null y la geolocalización se desactiva.
internal class GeoIpLocator(IOptions<GeoIpOptions> options, ILogger<GeoIpLocator> logger) : IGeoLocator, IDisposable
{
    private const int MaxNameLength = 128;

    private readonly Lazy<DatabaseReader?> _reader = new(() => OpenReader(options.Value.CityDatabasePath, logger), LazyThreadSafetyMode.ExecutionAndPublication);

    public bool IsAvailable => _reader.Value is not null;

    public GeoLocation? Locate(string? ip)
    {
        var reader = _reader.Value;
        if (reader is null)
            return null;

        var address = ParseAddress(ip);
        if (address is null || IPAddress.IsLoopback(address))
            return GeoLocation.Unknown;

        try
        {
            return FindLocation(reader, address);
        }
        catch (Exception ex) when (IsReaderFailure(ex))
        {
            // Un fallo del lector afecta solo a esta IP; no se registra la IP en el log.
            logger.LogDebug(ex, "GeoIP lookup failed; the request is marked without location");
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
            logger.LogWarning("GeoIP database path is not configured; geolocation is disabled");
            return null;
        }

        // Una ruta relativa se resuelve contra la carpeta de la aplicación (donde el publish deja geoip/), no contra el
        // directorio de trabajo, que depende de cómo se arranque el proceso. Path.Combine conserva las rutas absolutas.
        var fullPath = Path.Combine(AppContext.BaseDirectory, path);
        try
        {
            var reader = new DatabaseReader(fullPath, FileAccessMode.Memory);
            logger.LogInformation("GeoIP database loaded: {Path} ({BuildDate})", fullPath, reader.Metadata.BuildDate);
            return reader;
        }
        catch (Exception ex) when (IsReaderFailure(ex))
        {
            // No se propaga: Lazy guardaría la excepción y rompería el arranque y cada ingesta.
            logger.LogWarning(ex, "Could not open the GeoIP database {Path}; geolocation is disabled", fullPath);
            return null;
        }
    }

    // Archivo ausente, bloqueado o sin permisos, ruta inválida, y base vacía, dañada o de otro tipo (InvalidOperationException).
    // El lector crea los modelos por reflexión: un dato dañado también puede llegar como TargetInvocationException.
    private static bool IsReaderFailure(Exception exception)
    {
        return exception is InvalidDatabaseException or DeserializationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TargetInvocationException;
    }

    // Admite la IP con máscara ("1.2.3.4/32") y la IPv4 mapeada a IPv6.
    private static IPAddress? ParseAddress(string? ip)
    {
        if (!IPAddress.TryParse(ip?.Trim().Split('/')[0], out var address))
            return null;

        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static GeoLocation FindLocation(DatabaseReader reader, IPAddress address)
    {
        // Las IP privadas no están en la base: TryCity devuelve false.
        if (!reader.TryCity(address, out var city) || string.IsNullOrEmpty(city?.Country.IsoCode))
            return GeoLocation.Unknown;

        return new GeoLocation(city.Country.IsoCode.ToUpperInvariant(), Truncate(city.MostSpecificSubdivision.Name), Truncate(city.City.Name));
    }

    private static string? Truncate(string? value)
    {
        return value is { Length: > MaxNameLength } ? value[..MaxNameLength] : value;
    }
}

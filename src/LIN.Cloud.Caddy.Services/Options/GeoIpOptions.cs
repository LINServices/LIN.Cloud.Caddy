namespace LIN.Cloud.Caddy.Services.Options;

// Sección de configuración "GeoIp".
public class GeoIpOptions
{
    /// <summary>
    /// Ruta absoluta o relativa a AppContext.BaseDirectory de la base GeoLite2-City.
    /// </summary>
    public string? CityDatabasePath { get; init; } = "geoip/GeoLite2-City.mmdb";
}

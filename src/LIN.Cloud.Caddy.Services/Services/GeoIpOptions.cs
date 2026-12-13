namespace LIN.Cloud.Caddy.Services.Services;

// Sección de configuración "GeoIp".
public sealed class GeoIpOptions
{
    /// <summary>Ruta absoluta o relativa a AppContext.BaseDirectory de la base GeoLite2-City.</summary>
    public string? CityDatabasePath { get; set; } = "geoip/GeoLite2-City.mmdb";
}

using LIN.Cloud.Caddy.Models.Dtos.Telemetry;

namespace LIN.Cloud.Caddy.Services.Services.Telemetry;

public interface IGeoLocator
{
    /// <summary>
    /// true si la base GeoIP se abrió; fuerza la carga perezosa.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Ubicación de la IP; GeoLocation.Unknown si es privada, inválida o no está en la base; null si la base no está disponible.
    /// </summary>
    GeoLocation? Locate(string? ip);
}

namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Ubicación resuelta para una solicitud (relleno de la ubicación).
public record RequestLogGeo
{
    public string Id { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public string? Region { get; init; }
    public string? City { get; init; }
}

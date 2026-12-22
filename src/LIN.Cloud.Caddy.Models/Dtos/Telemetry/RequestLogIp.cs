namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Identificador e IP de una solicitud (relleno de la ubicación).
public record RequestLogIp
{
    public string Id { get; init; } = string.Empty;
    public string RemoteIp { get; init; } = string.Empty;
}

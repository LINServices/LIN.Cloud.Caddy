namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Ubicación resuelta para una solicitud (relleno de la ubicación).
public class RequestLogGeo
{
    public string Id { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string? Region { get; set; }
    public string? City { get; set; }
}

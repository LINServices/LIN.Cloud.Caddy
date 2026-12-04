namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Identificador e IP de una solicitud (relleno de la ubicación).
public class RequestLogIp
{
    public string Id { get; set; } = string.Empty;
    public string RemoteIp { get; set; } = string.Empty;
}

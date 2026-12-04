namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Identificador y URI de una solicitud (relleno de la columna Path).
public class RequestLogUri
{
    public string Id { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
}

namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Identificador y URI de una solicitud (relleno de la columna Path).
public record RequestLogUri
{
    public string Id { get; init; } = string.Empty;
    public string Uri { get; init; } = string.Empty;
}

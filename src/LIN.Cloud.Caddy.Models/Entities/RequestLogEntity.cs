using System.ComponentModel.DataAnnotations;

namespace LIN.Cloud.Caddy.Models.Entities;

// Una solicitud HTTP atendida por Caddy (proveniente de su access log).
public class RequestLogEntity
{
    // Hash determinista del evento: permite reenvíos (entrega at-least-once) sin duplicar.
    [Key]
    [MaxLength(64)]
    public string Id { get; init; } = string.Empty;

    // Momento (UTC) en que Caddy registró la solicitud.
    public DateTime Timestamp { get; init; }

    [MaxLength(255)]
    public string Host { get; init; } = string.Empty;

    [MaxLength(16)]
    public string Method { get; init; } = string.Empty;

    [MaxLength(2048)]
    public string Uri { get; init; } = string.Empty;

    // Ruta normalizada (sin query, segmentos variables como {id}); null en filas anteriores hasta el relleno.
    [MaxLength(512)]
    public string? Path { get; set; }

    public int Status { get; init; }

    public double DurationMs { get; init; }

    // Bytes enviados en la respuesta.
    public long Size { get; init; }

    [MaxLength(64)]
    public string RemoteIp { get; init; } = string.Empty;

    // País ISO alfa-2 en mayúsculas; "ZZ" = procesada sin ubicación; null = aún sin procesar.
    public string? Country { get; set; }

    [MaxLength(128)]
    public string? Region { get; set; }

    [MaxLength(128)]
    public string? City { get; set; }
}

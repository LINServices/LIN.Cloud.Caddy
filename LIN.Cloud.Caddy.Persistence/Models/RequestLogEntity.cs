using System.ComponentModel.DataAnnotations;

namespace LIN.Cloud.Caddy.Persistence.Models;

/// <summary>
/// Una solicitud HTTP atendida por Caddy (proveniente de su access log).
/// </summary>
public class RequestLogEntity
{
    /// <summary>
    /// Hash determinista del evento: permite reenvíos (entrega at-least-once) sin duplicar.
    /// </summary>
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Momento (UTC) en que Caddy registró la solicitud.
    /// </summary>
    public DateTime Timestamp { get; set; }

    [MaxLength(255)]
    public string Host { get; set; } = string.Empty;

    [MaxLength(16)]
    public string Method { get; set; } = string.Empty;

    [MaxLength(2048)]
    public string Uri { get; set; } = string.Empty;

    public int Status { get; set; }

    /// <summary>
    /// Tiempo total de la solicitud en milisegundos.
    /// </summary>
    public double DurationMs { get; set; }

    /// <summary>
    /// Bytes enviados en la respuesta.
    /// </summary>
    public long Size { get; set; }

    [MaxLength(64)]
    public string RemoteIp { get; set; } = string.Empty;
}

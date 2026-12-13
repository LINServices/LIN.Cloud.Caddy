using System.ComponentModel.DataAnnotations;

namespace LIN.Cloud.Caddy.Persistence.Entities;

// Servicio TCP crudo (Postgres, MongoDB, Redis...) publicado por Caddy (layer4) en un puerto propio.
public class TcpRouteEntity
{
    [Key]
    public string Id { get; set; } = string.Empty;

    // Puerto público donde escucha Caddy.
    public int ListenPort { get; set; }

    // Host (SNI) que enruta a este servicio. Vacío = cualquier conexión en el puerto.
    // Permite compartir un mismo puerto entre varios servicios (requiere TLS en el cliente).
    [MaxLength(450)]
    public string Host { get; set; } = string.Empty;

    // true = Caddy termina el TLS (certificado propio) y reenvía en claro al destino.
    // false = passthrough: el TLS lo resuelve el destino.
    public bool TerminateTls { get; set; }

    [Required]
    public string Target { get; set; } = "127.0.0.1";

    // Puerto del servicio destino.
    public int Port { get; set; }

    // Etiqueta informativa (postgres, mongo, redis, ...).
    public string Protocol { get; set; } = "tcp";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;

    // true = el certificado del host lo gestiona una política de api/Certificates; la ruta no entra en la política 0.
    public bool ManagedCertificate { get; set; }
}

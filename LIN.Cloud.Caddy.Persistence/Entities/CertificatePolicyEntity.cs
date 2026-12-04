using System.ComponentModel.DataAnnotations;
using LIN.Cloud.Caddy.Persistence.Enumerations;

namespace LIN.Cloud.Caddy.Persistence.Entities;

// Política de certificados adicional a la de plataforma (política 0). Se persiste para que /load la conserve.
public class CertificatePolicyEntity
{
    // "wc_{n}" (comodín) o "ind_{n}" (individual).
    [Key]
    [MaxLength(100)]
    public string Id { get; set; } = string.Empty;

    // Individual (HTTP-01/TLS-ALPN) o Wildcard (DNS-01 delegado).
    public CertificatePolicyKind Kind { get; set; }

    // Array JSON no vacío con los subjects, p. ej. ["*.miapp.com","miapp.com"].
    [Required]
    public string SubjectsJson { get; set; } = "[]";

    // Dominio al que se delega el reto DNS-01 (override_domain). Obligatorio si es Wildcard, null si es Individual.
    [MaxLength(253)]
    public string? ChallengeDomain { get; set; }

    // Dueño lógico de la política ("res:{domainResourceId}" o "res:{dbResourceId}").
    [MaxLength(100)]
    public string? Owner { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

using LIN.Cloud.Caddy.Persistence.Enumerations;

namespace LIN.Cloud.Caddy.Services.Dtos.Certificates;

/// <summary>
/// Alta o reemplazo de una política de certificados.
/// </summary>
/// <param name="Kind">Individual o Wildcard.</param>
/// <param name="Subjects">1-2 subjects en minúsculas (hostname o <c>*.hostname</c>).</param>
/// <param name="ChallengeDomain">Destino del reto DNS-01 (<c>override_domain</c>). Obligatorio en Wildcard, prohibido en Individual.</param>
/// <param name="Owner">Dueño lógico ("res:{id}").</param>
public record CertificatePolicyRequest(CertificatePolicyKind Kind, string[] Subjects, string? ChallengeDomain = null, string? Owner = null);

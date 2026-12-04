using LIN.Cloud.Caddy.Persistence.Enumerations;

namespace LIN.Cloud.Caddy.Services.Dtos.Certificates;

/// <summary>
/// Política de certificados persistida.
/// </summary>
public record CertificatePolicyDto(string Id, CertificatePolicyKind Kind, string[] Subjects, string? ChallengeDomain, string? Owner, DateTime CreatedAt);

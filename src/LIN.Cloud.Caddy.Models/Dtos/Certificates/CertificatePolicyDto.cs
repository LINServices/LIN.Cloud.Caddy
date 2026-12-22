using LIN.Cloud.Caddy.Models.Enums;

namespace LIN.Cloud.Caddy.Models.Dtos.Certificates;

/// <summary>
/// Política de certificados persistida.
/// </summary>
public record CertificatePolicyDto(string Id, CertificatePolicyKind Kind, string[] Subjects, string? ChallengeDomain, string? Owner, DateTime CreatedAt);

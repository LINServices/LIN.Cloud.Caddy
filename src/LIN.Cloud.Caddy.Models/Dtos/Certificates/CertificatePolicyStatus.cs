using LIN.Cloud.Caddy.Models.Enums;

namespace LIN.Cloud.Caddy.Models.Dtos.Certificates;

/// <summary>
/// Estado de los certificados de cada subject de una política.
/// </summary>
public record CertificatePolicyStatus(string Id, CertificatePolicyKind Kind, CertificateSubjectStatus[] Subjects);

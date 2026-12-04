using LIN.Cloud.Caddy.Persistence.Enumerations;

namespace LIN.Cloud.Caddy.Services.Dtos.Certificates;

/// <summary>
/// Estado de los certificados de cada subject de una política.
/// </summary>
public record CertificatePolicyStatus(string Id, CertificatePolicyKind Kind, CertificateSubjectStatus[] Subjects);

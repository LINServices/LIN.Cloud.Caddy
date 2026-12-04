namespace LIN.Cloud.Caddy.Services.Dtos.Certificates;

/// <summary>
/// Estado del certificado más reciente de un subject (fechas en UTC).
/// </summary>
public record CertificateSubjectStatus(string Subject, CertificateFileState State, DateTime? NotBefore, DateTime? NotAfter, string? Issuer);

namespace LIN.Cloud.Caddy.Persistence.Enumerations;

/// <summary>
/// Tipo de política de certificados gestionada por LIN.Cloud.Caddy.
/// </summary>
public enum CertificatePolicyKind
{
    /// <summary>
    /// Certificado individual por HTTP-01/TLS-ALPN (subjects sin comodín).
    /// </summary>
    Individual = 0,

    /// <summary>
    /// Certificado comodín por DNS-01 delegado (<c>override_domain</c>).
    /// </summary>
    Wildcard = 1
}

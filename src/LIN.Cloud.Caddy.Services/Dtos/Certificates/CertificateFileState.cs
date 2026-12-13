namespace LIN.Cloud.Caddy.Services.Dtos.Certificates;

/// <summary>
/// Presencia del certificado de un subject en el storage de Caddy.
/// </summary>
public enum CertificateFileState
{
    /// <summary>
    /// Aún no hay certificado emitido.
    /// </summary>
    Missing = 0,

    /// <summary>
    /// Hay al menos un certificado en el storage.
    /// </summary>
    Present = 1
}

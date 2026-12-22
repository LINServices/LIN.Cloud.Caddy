using LIN.Cloud.Caddy.Models.Dtos.Certificates;

namespace LIN.Cloud.Caddy.Services.Services.Certificates;

public interface ICertificateStorageReader
{
    /// <summary>
    /// Lee el certificado más reciente de un subject en <c>{StoragePath}/certificates/*/{name}/{name}.crt</c>.
    /// </summary>
    /// <param name="subject">Subject (hostname o <c>*.hostname</c>).</param>
    CertificateSubjectStatus Read(string subject);
}

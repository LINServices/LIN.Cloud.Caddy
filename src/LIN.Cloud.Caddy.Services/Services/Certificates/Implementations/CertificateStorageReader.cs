using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LIN.Cloud.Caddy.Models.Dtos.Certificates;
using LIN.Cloud.Caddy.Models.Enums;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LIN.Cloud.Caddy.Services.Services.Certificates.Implementations;

// Lee los certificados del storage de archivos de Caddy (certmagic): {StoragePath}/certificates/{issuer}/{name}/{name}.crt.
internal class CertificateStorageReader(IConfiguration configuration, ILogger<CertificateStorageReader>? logger = null) : ICertificateStorageReader
{
    private const string DefaultStoragePath = "/var/lib/caddy/.local/share/caddy";

    private readonly string _certificatesPath = Path.Combine(string.IsNullOrWhiteSpace(configuration["Tls:StoragePath"]) ? DefaultStoragePath : configuration["Tls:StoragePath"]!, "certificates");

    public CertificateSubjectStatus Read(string subject)
    {
        var name = StorageName(subject);
        if (name.Length == 0 || !Directory.Exists(_certificatesPath))
            return Missing(subject);

        // Puede haber un certificado por issuer (p. ej. staging y producción): gana el que vence más tarde.
        return IssuerDirectories()
            .Select(d => Path.Combine(d, name, $"{name}.crt"))
            .Where(File.Exists)
            .Select(p => TryRead(subject, p))
            .OfType<CertificateSubjectStatus>()
            .MaxBy(s => s.NotAfter) ?? Missing(subject);
    }

    private IEnumerable<string> IssuerDirectories()
    {
        try
        {
            return Directory.GetDirectories(_certificatesPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning(ex, "Could not list the certificate storage {Path}", _certificatesPath);
            return [];
        }
    }

    // El archivo .crt trae la cadena completa con la hoja primero; CreateFromPem toma el primer certificado.
    private CertificateSubjectStatus? TryRead(string subject, string path)
    {
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(File.ReadAllText(path));
            return new CertificateSubjectStatus(subject, CertificateFileState.Present, certificate.NotBefore.ToUniversalTime(), certificate.NotAfter.ToUniversalTime(), certificate.GetNameInfo(X509NameType.SimpleName, true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            logger?.LogWarning(ex, "Could not read the certificate {Path}", path);
            return null;
        }
    }

    // Nombre de la carpeta según certmagic: minúsculas, "*" -> "wildcard_"; nada que permita salir del storage.
    private static string StorageName(string subject)
    {
        var name = subject.Trim().ToLowerInvariant().Replace("*", "wildcard_");
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') && !name.Contains("..") ? name : string.Empty;
    }

    private static CertificateSubjectStatus Missing(string subject)
    {
        return new CertificateSubjectStatus(subject, CertificateFileState.Missing, null, null, null);
    }
}

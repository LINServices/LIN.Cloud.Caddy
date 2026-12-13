using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LIN.Cloud.Caddy.Services.Dtos.Certificates;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using Microsoft.Extensions.Configuration;
using Moq;

namespace LIN.Cloud.Caddy.Test;

public class CertificateStorageReaderTests : IDisposable
{
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), $"lin-caddy-storage-{Guid.NewGuid():N}");
    private readonly CertificateStorageReader _reader;

    public CertificateStorageReaderTests()
    {
        Directory.CreateDirectory(_storagePath);
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["Tls:StoragePath"]).Returns(_storagePath);
        _reader = new CertificateStorageReader(configuration.Object);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, true);
    }

    [Fact]
    public void Read_TwoIssuers_ReturnsNewestNotAfter()
    {
        // Preparación
        var now = DateTimeOffset.UtcNow;
        WriteCertificate("acme-v02.api.letsencrypt.org-directory", "pg1.miapp.com", "Old CA", now.AddDays(-60), now.AddDays(30));
        WriteCertificate("acme.zerossl.com-v2-dv90", "pg1.miapp.com", "New CA", now.AddDays(-1), now.AddDays(89));

        // Acción
        var status = _reader.Read("pg1.miapp.com");

        // Verificación
        Assert.Equal(CertificateFileState.Present, status.State);
        Assert.Equal("pg1.miapp.com", status.Subject);
        Assert.Equal("New CA", status.Issuer);
        Assert.Equal(DateTimeKind.Utc, status.NotAfter!.Value.Kind);
        Assert.True(Math.Abs((status.NotAfter.Value - now.AddDays(89).UtcDateTime).TotalSeconds) < 2);
    }

    [Fact]
    public void Read_Wildcard_UsesWildcardStorageName()
    {
        // Preparación
        var now = DateTimeOffset.UtcNow;
        WriteCertificate("acme-v02.api.letsencrypt.org-directory", "wildcard_.miapp.com", "R11", now.AddDays(-1), now.AddDays(89));

        // Acción
        var status = _reader.Read("*.miapp.com");

        // Verificación
        Assert.Equal(CertificateFileState.Present, status.State);
        Assert.Equal("*.miapp.com", status.Subject);
    }

    [Fact]
    public void Read_NoCertificate_ReturnsMissing()
    {
        // Acción
        var status = _reader.Read("pg9.miapp.com");

        // Verificación
        Assert.Equal(CertificateFileState.Missing, status.State);
        Assert.Null(status.NotAfter);
        Assert.Null(status.Issuer);
    }

    [Fact]
    public void Read_InvalidPem_ReturnsMissing()
    {
        // Preparación
        var directory = Path.Combine(_storagePath, "certificates", "issuer", "pg1.miapp.com");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "pg1.miapp.com.crt"), "no es un certificado");

        // Acción
        var status = _reader.Read("pg1.miapp.com");

        // Verificación
        Assert.Equal(CertificateFileState.Missing, status.State);
    }

    // Genera un certificado autofirmado y lo deja en {StoragePath}/certificates/{issuer}/{name}/{name}.crt.
    private void WriteCertificate(string issuerDirectory, string name, string issuerName, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={issuerName}", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(notBefore, notAfter);

        var directory = Path.Combine(_storagePath, "certificates", issuerDirectory, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"{name}.crt"), certificate.ExportCertificatePem());
    }
}

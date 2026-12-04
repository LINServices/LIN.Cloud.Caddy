using LIN.Cloud.Caddy.Services.Dtos.Certificates;

namespace LIN.Cloud.Caddy.Services.Services;

public interface ICertificatePolicyService
{
    /// <summary>
    /// Crea o reemplaza una política de certificados y la aplica en Caddy.
    /// </summary>
    /// <param name="id">Id de la política ("wc_{n}" o "ind_{n}").</param>
    /// <param name="request">Datos de la política.</param>
    /// <returns>Código HTTP (200, 400, 409, 502), código de error ("invalid_policy", "subject_owned_by_other", "caddy_rejected") y la política guardada.</returns>
    Task<(int Status, string? Error, CertificatePolicyDto? Policy)> UpsertAsync(string id, CertificatePolicyRequest request);

    /// <summary>
    /// Elimina una política y la quita de Caddy. Si no existe se considera exitoso.
    /// </summary>
    /// <param name="id">Id de la política.</param>
    /// <returns>Código HTTP (200, 502) y código de error.</returns>
    Task<(int Status, string? Error)> DeleteAsync(string id);

    /// <summary>
    /// Estado de los certificados de la política leído del storage de Caddy, o null si la política no existe.
    /// </summary>
    /// <param name="id">Id de la política.</param>
    Task<CertificatePolicyStatus?> StatusAsync(string id);

    /// <summary>
    /// Lista las políticas persistidas.
    /// </summary>
    Task<IReadOnlyList<CertificatePolicyDto>> ReadAllAsync();
}

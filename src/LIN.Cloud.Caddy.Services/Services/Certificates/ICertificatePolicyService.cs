using LIN.Cloud.Caddy.Models.Dtos.Certificates;
using LIN.Cloud.Caddy.Models.Dtos.Certificates.Requests;
using LIN.Cloud.Caddy.Models.Results;

namespace LIN.Cloud.Caddy.Services.Services.Certificates;

public interface ICertificatePolicyService
{
    /// <summary>
    /// Crea o reemplaza una política de certificados y la aplica en Caddy.
    /// </summary>
    /// <param name="id">Id de la política ("wc_{n}" o "ind_{n}").</param>
    /// <param name="request">Datos de la política.</param>
    /// <returns>La política guardada, o uno de los códigos de CertificatePolicyErrors.</returns>
    Task<Result<CertificatePolicyDto>> UpsertAsync(string id, CertificatePolicyRequest request);

    /// <summary>
    /// Elimina una política y la quita de Caddy. Si no existe se considera exitoso.
    /// </summary>
    /// <param name="id">Id de la política.</param>
    /// <returns>El id de la política, o uno de los códigos de CertificatePolicyErrors.</returns>
    Task<Result<string>> DeleteAsync(string id);

    /// <summary>
    /// Estado de los certificados de la política leído del storage de Caddy. Falla con NotFound si la política no existe.
    /// </summary>
    /// <param name="id">Id de la política.</param>
    Task<Result<CertificatePolicyStatus>> StatusAsync(string id);

    /// <summary>
    /// Lista las políticas persistidas.
    /// </summary>
    Task<IReadOnlyList<CertificatePolicyDto>> ReadAllAsync();
}

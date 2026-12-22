using LIN.Cloud.Caddy.Models.Dtos.Certificates;
using LIN.Cloud.Caddy.Models.Dtos.Certificates.Requests;
using LIN.Cloud.Caddy.Services.Constants;
using LIN.Cloud.Caddy.Services.Services.Certificates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Presentation.Controllers;

/// <summary>
/// Políticas de certificados adicionales (individuales y comodín) gestionadas en Caddy.
/// </summary>
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class CertificatesController(ICertificatePolicyService certificatePolicyService) : ControllerBase
{
    /// <summary>
    /// Crea o reemplaza una política. Responde 400 invalid_policy, 409 subject_owned_by_other o 502 caddy_rejected.
    /// </summary>
    /// <param name="id">Id de la política ("wc_{n}" o "ind_{n}").</param>
    /// <param name="request">Datos de la política.</param>
    [HttpPut("{id}")]
    public async Task<IActionResult> UpsertAsync(string id, [FromBody] CertificatePolicyRequest request)
    {
        var result = await certificatePolicyService.UpsertAsync(id, request);
        return result.IsSuccess ? Ok(result.Value) : Failure(result.Error);
    }

    /// <summary>
    /// Elimina una política (200 también si no existe). Responde 502 caddy_rejected si Caddy no acepta el cambio.
    /// </summary>
    /// <param name="id">Id de la política.</param>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteAsync(string id)
    {
        var result = await certificatePolicyService.DeleteAsync(id);
        return result.IsSuccess ? Ok() : Failure(result.Error);
    }

    /// <summary>
    /// Estado de los certificados de una política. Responde 404 si la política no existe.
    /// </summary>
    /// <param name="id">Id de la política.</param>
    [HttpGet("{id}/status")]
    public async Task<IActionResult> GetStatusAsync(string id)
    {
        var result = await certificatePolicyService.StatusAsync(id);
        return result.IsSuccess ? Ok(result.Value) : NotFound();
    }

    /// <summary>
    /// Lista todas las políticas persistidas.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAllAsync()
    {
        return Ok(await certificatePolicyService.ReadAllAsync());
    }

    // Cuerpo de error común: { "error": uno de los códigos de CertificatePolicyErrors }.
    private ObjectResult Failure(string error)
    {
        var statusCode = error switch
        {
            CertificatePolicyErrors.InvalidPolicy => StatusCodes.Status400BadRequest,
            CertificatePolicyErrors.SubjectOwnedByOther => StatusCodes.Status409Conflict,
            CertificatePolicyErrors.CaddyRejected => StatusCodes.Status502BadGateway,
            _ => StatusCodes.Status500InternalServerError
        };

        return StatusCode(statusCode, new { error });
    }
}

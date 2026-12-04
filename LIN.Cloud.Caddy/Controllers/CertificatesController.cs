using LIN.Cloud.Caddy.Services.Dtos.Certificates;
using LIN.Cloud.Caddy.Services.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Controllers;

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
    [HttpPut("{id}")]
    public async Task<IActionResult> Upsert(string id, [FromBody] CertificatePolicyRequest request)
    {
        var (status, error, policy) = await certificatePolicyService.UpsertAsync(id, request);
        if (status != StatusCodes.Status200OK || policy is null)
            return Failure(status, error);

        return Ok(policy);
    }

    /// <summary>
    /// Elimina una política (200 también si no existe). Responde 502 caddy_rejected si Caddy no acepta el cambio.
    /// </summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var (status, error) = await certificatePolicyService.DeleteAsync(id);
        if (status != StatusCodes.Status200OK)
            return Failure(status, error);

        return Ok();
    }

    /// <summary>
    /// Estado de los certificados de una política. Responde 404 si la política no existe.
    /// </summary>
    [HttpGet("{id}/status")]
    public async Task<IActionResult> Status(string id)
    {
        var status = await certificatePolicyService.StatusAsync(id);
        if (status is null)
            return NotFound();

        return Ok(status);
    }

    /// <summary>
    /// Lista todas las políticas persistidas.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await certificatePolicyService.ReadAllAsync());
    }

    // Cuerpo de error común: { "error": "invalid_policy" | "subject_owned_by_other" | "caddy_rejected" }.
    private ObjectResult Failure(int status, string? error)
    {
        var code = status is >= 400 and <= 599 ? status : StatusCodes.Status500InternalServerError;
        return StatusCode(code, new { error });
    }
}

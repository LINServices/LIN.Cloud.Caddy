using LIN.Cloud.Caddy.Models.Dtos.ApiKeys.Requests;
using LIN.Cloud.Caddy.Services.Services.ApiKeys;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Presentation.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/[controller]")]
public class AuthController(IApiKeyService apiKeyService) : ControllerBase
{
    /// <summary>
    /// Lista todas las API Keys registradas.
    /// </summary>
    [HttpGet("keys")]
    public async Task<IActionResult> GetKeysAsync()
    {
        return Ok(await apiKeyService.GetAllKeysAsync());
    }

    /// <summary>
    /// Genera una nueva API Key. Responde 400 si no se indica descripción.
    /// </summary>
    [HttpPost("generate")]
    public async Task<IActionResult> GenerateAsync([FromBody] KeyGenerationRequest request)
    {
        var result = await apiKeyService.GenerateKeyAsync(request.Description);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Desactiva una API Key. Responde 404 si no existe.
    /// </summary>
    /// <param name="key">Valor completo de la clave.</param>
    [HttpDelete("deactivate/{key}")]
    public async Task<IActionResult> DeactivateAsync(string key)
    {
        var result = await apiKeyService.DeactivateKeyAsync(key);
        return result.IsSuccess ? Ok(result.Value) : NotFound(result.Error);
    }
}

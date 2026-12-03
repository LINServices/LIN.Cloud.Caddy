using LIN.Cloud.Caddy.Dtos.Requests;
using LIN.Cloud.Caddy.Services.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/[controller]")]
public class AuthController(IApiKeyService apiKeyService) : ControllerBase
{
    /// <summary>
    /// Lista todas las API Keys registradas.
    /// </summary>
    [HttpGet("keys")]
    public async Task<IActionResult> GetKeys()
    {
        var keys = await apiKeyService.GetAllKeys();
        return Ok(keys);
    }

    /// <summary>
    /// Genera una nueva API Key. Responde 400 si no se indica descripción.
    /// </summary>
    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] KeyGenerationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Description))
            return BadRequest("Description is required.");

        var newKey = await apiKeyService.GenerateKey(request.Description);
        return Ok(newKey);
    }

    /// <summary>
    /// Desactiva una API Key. Responde 404 si no existe.
    /// </summary>
    [HttpDelete("deactivate/{key}")]
    public async Task<IActionResult> Deactivate(string key)
    {
        var deactivated = await apiKeyService.DeactivateKey(key);
        if (!deactivated)
            return NotFound("Key not found.");

        return Ok("Key deactivated.");
    }
}

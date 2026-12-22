using System.Reflection;
using LIN.Cloud.Caddy.Models.Dtos.Routes.Requests;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using LIN.Cloud.Caddy.Services.Services.Routes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Presentation.Controllers;

/// <summary>
/// Rutas HTTP publicadas por Caddy.
/// </summary>
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ClientController(IRouteService routeService, ICaddyService caddyService) : ControllerBase
{
    /// <summary>
    /// Registra una ruta HTTP en Caddy. Responde 400 si el registro no es válido.
    /// </summary>
    [HttpPost("register")]
    public async Task<IActionResult> RegisterAsync([FromBody] RegistrationRequest request)
    {
        var result = await routeService.CreateRegistrationAsync(request.Id, request.Host, request.Port, request.Target, request.IsActive, request.Owner);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Activa o desactiva una ruta registrada. Responde 400 si no existe o si Caddy no acepta el cambio.
    /// </summary>
    /// <param name="id">Id del registro.</param>
    /// <param name="request">Nuevo estado.</param>
    [HttpPatch("{id}/state")]
    public async Task<IActionResult> UpdateStateAsync(string id, [FromBody] UpdateStateRequest request)
    {
        var result = await routeService.UpdateStateAsync(id, request.IsActive);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Elimina una ruta registrada (200 también si no existe). Responde 400 si Caddy no acepta el cambio.
    /// </summary>
    /// <param name="id">Id del registro.</param>
    [HttpDelete("remove/{id}")]
    public async Task<IActionResult> RemoveAsync(string id)
    {
        var result = await routeService.DeleteRegistrationAsync(id);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Vuelve a cargar en Caddy todas las rutas guardadas. Responde 500 si Caddy no las acepta.
    /// </summary>
    [HttpPost("restore")]
    public async Task<IActionResult> RestoreAsync()
    {
        var result = await routeService.RestoreAllAsync();
        if (!result.IsSuccess)
            return StatusCode(StatusCodes.Status500InternalServerError, result.Error);

        return Ok(new { Message = "Restore process completed.", Count = result.Value });
    }

    /// <summary>
    /// Devuelve la versión del servicio y la de Caddy.
    /// </summary>
    [HttpGet("version")]
    public async Task<IActionResult> GetVersionAsync()
    {
        var projectVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "Unknown";
        var caddyVersion = await caddyService.GetVersionAsync();

        return Ok(new { ProjectVersion = projectVersion, CaddyVersion = caddyVersion });
    }
}

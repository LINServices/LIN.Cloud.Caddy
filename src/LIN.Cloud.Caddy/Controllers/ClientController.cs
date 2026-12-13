using System.Reflection;
using LIN.Cloud.Caddy.Dtos.Requests;
using LIN.Cloud.Caddy.Services.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ClientController(IRouteService routeService) : ControllerBase
{
    /// <summary>
    /// Registra una ruta HTTP en Caddy. Responde 400 si el registro no es válido.
    /// </summary>
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegistrationRequest request)
    {
        var (success, message) = await routeService.CreateRegistration(request.Id, request.Host, request.Port, request.Target, request.IsActive, request.Owner);
        if (!success)
            return BadRequest(message);

        return Ok(message);
    }

    /// <summary>
    /// Activa o desactiva una ruta registrada.
    /// </summary>
    [HttpPatch("{id}/state")]
    public async Task<IActionResult> UpdateState(string id, [FromBody] UpdateStateRequest request)
    {
        var (success, message) = await routeService.UpdateState(id, request.IsActive);
        if (!success)
            return BadRequest(message);

        return Ok(message);
    }

    /// <summary>
    /// Elimina una ruta registrada.
    /// </summary>
    [HttpDelete("remove/{id}")]
    public async Task<IActionResult> Remove(string id)
    {
        var (success, message) = await routeService.DeleteRegistration(id);
        if (!success)
            return BadRequest(message);

        return Ok(message);
    }

    /// <summary>
    /// Vuelve a cargar en Caddy todas las rutas guardadas. Responde 500 si Caddy no las acepta.
    /// </summary>
    [HttpPost("restore")]
    public async Task<IActionResult> Restore()
    {
        var (success, count) = await routeService.RestoreAll();
        if (!success)
            return StatusCode(500, "Failed to restore routes to Caddy.");

        return Ok(new { Message = "Restore process completed.", Count = count });
    }

    /// <summary>
    /// Devuelve la versión del servicio y la de Caddy.
    /// </summary>
    [HttpGet("version")]
    public async Task<IActionResult> GetClientVersion()
    {
        var projectVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "Unknown";
        var caddyVersion = await routeService.GetCaddyVersion();

        return Ok(new
        {
            ProjectVersion = projectVersion,
            CaddyVersion = caddyVersion
        });
    }
}

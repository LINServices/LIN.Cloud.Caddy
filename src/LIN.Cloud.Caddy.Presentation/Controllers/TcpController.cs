using LIN.Cloud.Caddy.Models.Dtos.Routes.Requests;
using LIN.Cloud.Caddy.Services.Services.Routes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Presentation.Controllers;

/// <summary>
/// Servicios TCP crudos (Postgres, MongoDB, Redis...) publicados por Caddy mediante layer4.
/// </summary>
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class TcpController(ITcpRouteService tcpRouteService) : ControllerBase
{
    /// <summary>
    /// Registra un servicio TCP en Caddy. Responde 400 si el registro no es válido.
    /// </summary>
    [HttpPost("register")]
    public async Task<IActionResult> RegisterAsync([FromBody] TcpRegistrationRequest request)
    {
        var result = await tcpRouteService.CreateRegistrationAsync(request.Id, request.ListenPort, request.Host, request.Port, request.Target, request.Protocol, request.TerminateTls, request.IsActive, request.ManagedCertificate);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Lista todos los servicios TCP registrados.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAllAsync()
    {
        return Ok(await tcpRouteService.GetAllAsync());
    }

    /// <summary>
    /// Activa o desactiva un servicio TCP registrado. Responde 400 si no existe o si Caddy no acepta el cambio.
    /// </summary>
    /// <param name="id">Id del registro.</param>
    /// <param name="request">Nuevo estado.</param>
    [HttpPatch("{id}/state")]
    public async Task<IActionResult> UpdateStateAsync(string id, [FromBody] UpdateStateRequest request)
    {
        var result = await tcpRouteService.UpdateStateAsync(id, request.IsActive);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Elimina un servicio TCP registrado. Responde 400 si no se pudo eliminar.
    /// </summary>
    /// <param name="id">Id del registro.</param>
    [HttpDelete("remove/{id}")]
    public async Task<IActionResult> RemoveAsync(string id)
    {
        var result = await tcpRouteService.DeleteRegistrationAsync(id);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Vuelve a cargar en Caddy todos los servicios TCP guardados. Responde 500 si Caddy no los acepta.
    /// </summary>
    [HttpPost("restore")]
    public async Task<IActionResult> RestoreAsync()
    {
        var result = await tcpRouteService.RestoreAllAsync();
        if (!result.IsSuccess)
            return StatusCode(StatusCodes.Status500InternalServerError, result.Error);

        return Ok(new { Message = "Restore process completed.", Count = result.Value });
    }
}

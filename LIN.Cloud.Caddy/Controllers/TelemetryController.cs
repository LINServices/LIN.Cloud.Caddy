using LIN.Cloud.Caddy.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Controllers;

/// <summary>
/// Telemetría de Caddy por host: cantidad de solicitudes, códigos de estado y tiempos de respuesta.
/// Todas las fechas son UTC; sin 'from'/'to' se usan las últimas 24 horas.
/// </summary>
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class TelemetryController(ITelemetryService telemetryService, ILogger<TelemetryController> logger) : ControllerBase
{
    /// <summary>
    /// Recibe access logs de Caddy (NDJSON o arreglo JSON), enviados por el agente (Vector).
    /// Responde 200 solo cuando el lote quedó guardado; ante error responde 503 y el agente reintenta.
    /// </summary>
    [HttpPost("ingest")]
    [RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> Ingest()
    {
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync();

        try
        {
            var result = await telemetryService.Ingest(payload);
            if (result.Invalid > 0)
                logger.LogWarning("Telemetría: {Invalid} de {Received} eventos inválidos descartados.", result.Invalid, result.Received);

            return Ok(result);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Telemetría: no se pudo guardar el lote; el agente lo reintentará.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "No se pudo guardar el lote.");
        }
    }

    /// <summary>
    /// Resumen de todos los hosts, ordenado por cantidad de solicitudes.
    /// </summary>
    [HttpGet("hosts")]
    public async Task<IActionResult> GetSummary([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Ok(await telemetryService.GetSummary(from, to));
    }

    /// <summary>
    /// Resumen de un host.
    /// </summary>
    [HttpGet("hosts/{host}")]
    public async Task<IActionResult> GetHost(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var summary = await telemetryService.GetHostSummary(host, from, to);
        if (summary is null)
            return NotFound($"Sin solicitudes registradas para '{host}' en el rango.");

        return Ok(summary);
    }

    /// <summary>
    /// Serie temporal de un host. interval: 1m, 5m, 15m, 1h (por defecto), 6h, 1d...
    /// </summary>
    [HttpGet("hosts/{host}/timeline")]
    public async Task<IActionResult> GetTimeline(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? interval)
    {
        var (success, message, data) = await telemetryService.GetTimeline(host, from, to, interval);
        if (!success)
            return BadRequest(message);

        return Ok(data);
    }

    /// <summary>
    /// Cantidad de respuestas por código de estado de un host.
    /// </summary>
    [HttpGet("hosts/{host}/status")]
    public async Task<IActionResult> GetStatus(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Ok(await telemetryService.GetStatusCounts(host, from, to));
    }
}

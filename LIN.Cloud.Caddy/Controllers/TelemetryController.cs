using LIN.Cloud.Caddy.Services.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Controllers;

/// <summary>
/// Telemetría de Caddy por host: cantidad de solicitudes, códigos de estado y tiempos de respuesta.
/// Todas las fechas son UTC; sin 'from'/'to' se usan las últimas 24 horas.
/// </summary>
/// <remarks>
/// Los endpoints por host aceptan uno o varios hosts y los agregan como si fueran uno solo:
/// GET api/telemetry/summary?host=app.com&amp;host=www.app.com (también host=app.com,www.app.com)
/// GET api/telemetry/hosts/app.com,www.app.com (forma por ruta, compatible con la anterior)
/// </remarks>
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
    /// Resumen de uno o varios hosts agrupados. Responde 404 si no hay solicitudes en el rango.
    /// </summary>
    [HttpGet("summary")]
    public Task<IActionResult> GetGroup([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Summary(hosts, from, to);
    }

    /// <summary>
    /// Resumen de uno o varios hosts (separados por coma) agrupados. Responde 404 si no hay solicitudes en el rango.
    /// </summary>
    [HttpGet("hosts/{host}")]
    public Task<IActionResult> GetHost(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Summary([host], from, to);
    }

    /// <summary>
    /// Serie temporal de uno o varios hosts agrupados. interval: 1m, 5m, 15m, 1h (por defecto), 6h, 1d...
    /// </summary>
    [HttpGet("timeline")]
    public Task<IActionResult> GetGroupTimeline([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? interval)
    {
        return Timeline(hosts, from, to, interval);
    }

    /// <summary>
    /// Serie temporal de uno o varios hosts (separados por coma) agrupados.
    /// </summary>
    [HttpGet("hosts/{host}/timeline")]
    public Task<IActionResult> GetTimeline(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? interval)
    {
        return Timeline([host], from, to, interval);
    }

    /// <summary>
    /// Respuestas por código de estado de uno o varios hosts agrupados.
    /// </summary>
    [HttpGet("status")]
    public Task<IActionResult> GetGroupStatus([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Status(hosts, from, to);
    }

    /// <summary>
    /// Respuestas por código de estado de uno o varios hosts (separados por coma) agrupados.
    /// </summary>
    [HttpGet("hosts/{host}/status")]
    public Task<IActionResult> GetStatus(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Status([host], from, to);
    }

    /// <summary>
    /// Solicitudes del grupo de hosts agrupadas por método y ruta (top por cantidad).
    /// </summary>
    [HttpGet("routes")]
    public async Task<IActionResult> GetGroupRoutes([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? search, [FromQuery] int? top)
    {
        var (success, message, data) = await telemetryService.GetRoutes(hosts, from, to, search, top);
        return success ? Ok(data) : BadRequest(message);
    }

    /// <summary>
    /// Solicitudes del grupo de hosts agrupadas por país ("ZZ" sin ubicación; null aún sin procesar).
    /// </summary>
    [HttpGet("countries")]
    public async Task<IActionResult> GetGroupCountries([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var (success, message, data) = await telemetryService.GetCountries(hosts, from, to);
        return success ? Ok(data) : BadRequest(message);
    }

    private async Task<IActionResult> Summary(string[] hosts, DateTime? from, DateTime? to)
    {
        var (success, message, data) = await telemetryService.GetHostSummary(hosts, from, to);
        if (!success)
            return BadRequest(message);

        if (data is null)
            return NotFound($"Sin solicitudes registradas para '{string.Join(",", hosts)}' en el rango.");

        return Ok(data);
    }

    private async Task<IActionResult> Timeline(string[] hosts, DateTime? from, DateTime? to, string? interval)
    {
        var (success, message, data) = await telemetryService.GetTimeline(hosts, from, to, interval);
        return success ? Ok(data) : BadRequest(message);
    }

    private async Task<IActionResult> Status(string[] hosts, DateTime? from, DateTime? to)
    {
        var (success, message, data) = await telemetryService.GetStatusCounts(hosts, from, to);
        return success ? Ok(data) : BadRequest(message);
    }
}

using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Models.Dtos.Telemetry;
using LIN.Cloud.Caddy.Services.Services.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LIN.Cloud.Caddy.Presentation.Controllers;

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
    private const int MaxBatchBytes = 50 * 1024 * 1024;

    /// <summary>
    /// Recibe access logs de Caddy (NDJSON o arreglo JSON), enviados por el agente (Vector).
    /// Responde 200 solo cuando el lote quedó guardado; ante error responde 503 y el agente reintenta.
    /// </summary>
    [HttpPost("ingest")]
    [RequestSizeLimit(MaxBatchBytes)]
    public async Task<IActionResult> IngestAsync()
    {
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync();

        try
        {
            var result = await telemetryService.IngestAsync(payload);
            LogInvalidEvents(result);
            return Ok(result);
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            logger.LogError(ex, "Could not store the telemetry batch; the agent will retry it");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Could not store the batch.");
        }
    }

    /// <summary>
    /// Resumen de todos los hosts, ordenado por cantidad de solicitudes.
    /// </summary>
    [HttpGet("hosts")]
    public async Task<IActionResult> GetSummaryAsync([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return Ok(await telemetryService.GetSummaryAsync(from, to));
    }

    /// <summary>
    /// Resumen de uno o varios hosts agrupados. Responde 404 si no hay solicitudes en el rango.
    /// </summary>
    [HttpGet("summary")]
    public async Task<IActionResult> GetGroupAsync([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var result = await telemetryService.GetHostSummaryAsync(hosts, from, to);
        if (!result.IsSuccess)
            return BadRequest(result.Error);

        if (result.Value is null)
            return NotFound($"No requests recorded for '{string.Join(",", hosts)}' in the range.");

        return Ok(result.Value);
    }

    /// <summary>
    /// Resumen de uno o varios hosts (separados por coma) agrupados. Responde 404 si no hay solicitudes en el rango.
    /// </summary>
    [HttpGet("hosts/{host}")]
    public async Task<IActionResult> GetHostAsync(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return await GetGroupAsync([host], from, to);
    }

    /// <summary>
    /// Serie temporal de uno o varios hosts agrupados.
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango.</param>
    /// <param name="interval">Tamaño de cada intervalo: 1m, 5m, 15m, 1h (por defecto), 6h, 1d...</param>
    [HttpGet("timeline")]
    public async Task<IActionResult> GetGroupTimelineAsync([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? interval)
    {
        var result = await telemetryService.GetTimelineAsync(hosts, from, to, interval);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Serie temporal de uno o varios hosts (separados por coma) agrupados.
    /// </summary>
    [HttpGet("hosts/{host}/timeline")]
    public async Task<IActionResult> GetHostTimelineAsync(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? interval)
    {
        return await GetGroupTimelineAsync([host], from, to, interval);
    }

    /// <summary>
    /// Respuestas por código de estado de uno o varios hosts agrupados.
    /// </summary>
    [HttpGet("status")]
    public async Task<IActionResult> GetGroupStatusAsync([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var result = await telemetryService.GetStatusCountsAsync(hosts, from, to);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Respuestas por código de estado de uno o varios hosts (separados por coma) agrupados.
    /// </summary>
    [HttpGet("hosts/{host}/status")]
    public async Task<IActionResult> GetHostStatusAsync(string host, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        return await GetGroupStatusAsync([host], from, to);
    }

    /// <summary>
    /// Solicitudes del grupo de hosts agrupadas por método y ruta (top por cantidad).
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango; como máximo 31 días después del inicio.</param>
    /// <param name="search">Texto que debe contener la ruta.</param>
    /// <param name="top">Máximo de rutas (1 a 500); por defecto 100.</param>
    [HttpGet("routes")]
    public async Task<IActionResult> GetGroupRoutesAsync([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? search, [FromQuery] int? top)
    {
        var result = await telemetryService.GetRoutesAsync(hosts, from, to, search, top);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    /// <summary>
    /// Solicitudes del grupo de hosts agrupadas por país ("ZZ" sin ubicación; null aún sin procesar).
    /// </summary>
    /// <param name="hosts">Hosts del grupo; admite valores separados por comas.</param>
    /// <param name="from">Inicio del rango.</param>
    /// <param name="to">Fin del rango; como máximo 31 días después del inicio.</param>
    [HttpGet("countries")]
    public async Task<IActionResult> GetGroupCountriesAsync([FromQuery(Name = "host")] string[] hosts, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var result = await telemetryService.GetCountriesAsync(hosts, from, to);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    private void LogInvalidEvents(IngestResult result)
    {
        if (result.Invalid > 0)
            logger.LogWarning("{Invalid} of {Received} invalid telemetry events discarded", result.Invalid, result.Received);
    }
}

namespace LIN.Cloud.Caddy.Services.Models;

/// <summary>
/// Resultado de procesar un lote de access logs.
/// </summary>
/// <param name="Received">Eventos recibidos en el lote.</param>
/// <param name="Inserted">Eventos nuevos guardados (los ya existentes se ignoran).</param>
/// <param name="Invalid">Líneas que no son un access log válido de Caddy (se descartan).</param>
public record IngestResult(int Received, int Inserted, int Invalid);

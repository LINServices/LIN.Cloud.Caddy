namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Resultado de procesar un lote de access logs. Inserted excluye los eventos ya existentes;
// Invalid cuenta las líneas que no son un access log válido de Caddy (se descartan).
public record IngestResult(int Received, int Inserted, int Invalid);

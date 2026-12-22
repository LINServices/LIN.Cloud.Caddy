namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Resumen de solicitudes de un host en un rango de tiempo.
public record HostTelemetrySummary
{
    public string Host { get; init; } = string.Empty;
    public long Total { get; init; }
    public long Status2xx { get; init; }
    public long Status3xx { get; init; }
    public long Status4xx { get; init; }
    public long Status5xx { get; init; }
    public double AvgDurationMs { get; init; }
    public double MaxDurationMs { get; init; }
    public long TotalBytes { get; init; }
}

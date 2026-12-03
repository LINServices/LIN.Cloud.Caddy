namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Resumen de solicitudes de un host en un rango de tiempo.
public class HostTelemetrySummary
{
    public string Host { get; set; } = string.Empty;
    public long Total { get; set; }
    public long Status2xx { get; set; }
    public long Status3xx { get; set; }
    public long Status4xx { get; set; }
    public long Status5xx { get; set; }
    public double AvgDurationMs { get; set; }
    public double MaxDurationMs { get; set; }
    public long TotalBytes { get; set; }
}

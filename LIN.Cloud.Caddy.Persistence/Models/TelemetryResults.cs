namespace LIN.Cloud.Caddy.Persistence.Models;

/// <summary>
/// Resumen de solicitudes de un host en un rango de tiempo.
/// </summary>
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

/// <summary>
/// Punto de una serie temporal (un intervalo) de un host.
/// </summary>
public class TelemetryBucket
{
    public DateTime Start { get; set; }
    public long Total { get; set; }
    public long Status2xx { get; set; }
    public long Status3xx { get; set; }
    public long Status4xx { get; set; }
    public long Status5xx { get; set; }
    public double AvgDurationMs { get; set; }
    public double MaxDurationMs { get; set; }
}

/// <summary>
/// Cantidad de respuestas por código de estado.
/// </summary>
public class StatusCount
{
    public int Status { get; set; }
    public long Total { get; set; }
    public double AvgDurationMs { get; set; }
}

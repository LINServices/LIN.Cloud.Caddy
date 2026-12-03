namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Punto de una serie temporal (un intervalo) de un host.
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

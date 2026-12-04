namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Solicitudes agrupadas por método y ruta.
public class RouteTelemetry
{
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public long Total { get; set; }
    public long Status4xx { get; set; }
    public long Status5xx { get; set; }
    public double AvgDurationMs { get; set; }
    public double P95DurationMs { get; set; }
    public double MaxDurationMs { get; set; }
}

namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Solicitudes agrupadas por método y ruta.
public record RouteTelemetry
{
    public string Method { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public long Total { get; init; }
    public long Status4xx { get; init; }
    public long Status5xx { get; init; }
    public double AvgDurationMs { get; init; }
    public double P95DurationMs { get; init; }
    public double MaxDurationMs { get; init; }
}

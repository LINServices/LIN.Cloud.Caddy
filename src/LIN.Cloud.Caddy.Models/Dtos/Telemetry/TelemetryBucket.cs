namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Punto de una serie temporal (un intervalo) de un host.
public record TelemetryBucket
{
    public DateTime Start { get; init; }
    public long Total { get; init; }
    public long Status2xx { get; init; }
    public long Status3xx { get; init; }
    public long Status4xx { get; init; }
    public long Status5xx { get; init; }
    public double AvgDurationMs { get; init; }
    public double MaxDurationMs { get; init; }
}

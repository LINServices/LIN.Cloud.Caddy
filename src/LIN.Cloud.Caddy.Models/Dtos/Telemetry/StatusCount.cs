namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Cantidad de respuestas por código de estado.
public record StatusCount
{
    public int Status { get; init; }
    public long Total { get; init; }
    public double AvgDurationMs { get; init; }
}

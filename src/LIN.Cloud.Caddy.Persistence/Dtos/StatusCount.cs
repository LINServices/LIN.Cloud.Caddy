namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Cantidad de respuestas por código de estado.
public class StatusCount
{
    public int Status { get; set; }
    public long Total { get; set; }
    public double AvgDurationMs { get; set; }
}

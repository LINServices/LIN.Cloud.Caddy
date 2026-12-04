namespace LIN.Cloud.Caddy.Persistence.Dtos;

// Solicitudes agrupadas por país.
public class CountryTelemetry
{
    /// <summary>ISO alfa-2; "ZZ" sin ubicación; null aún sin procesar.</summary>
    public string? Country { get; set; }
    public long Total { get; set; }
}

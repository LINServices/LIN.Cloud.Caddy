namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

// Solicitudes agrupadas por país.
public record CountryTelemetry
{
    // ISO alfa-2; "ZZ" = sin ubicación; null = aún sin procesar.
    public string? Country { get; init; }

    public long Total { get; init; }
}

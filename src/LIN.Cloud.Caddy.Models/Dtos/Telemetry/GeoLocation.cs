namespace LIN.Cloud.Caddy.Models.Dtos.Telemetry;

/// <summary>
/// Ubicación de una IP: país ISO alfa-2 en mayúsculas ("ZZ" = sin ubicación), región y ciudad en inglés.
/// </summary>
public record GeoLocation(string Country, string? Region, string? City)
{
    public static GeoLocation Unknown { get; } = new("ZZ", null, null);
}

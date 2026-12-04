namespace LIN.Cloud.Caddy.Services.Services;

/// <summary>
/// Ubicación de una IP: país ISO alfa-2 en mayúsculas ("ZZ" = sin ubicación), región y ciudad en inglés.
/// </summary>
public sealed record GeoLocation(string Country, string? Region, string? City)
{
    public static GeoLocation Unknown { get; } = new("ZZ", null, null);
}

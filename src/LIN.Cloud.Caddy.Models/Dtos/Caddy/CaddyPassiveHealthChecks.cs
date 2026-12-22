using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

/// <summary>
/// Health check pasivo: un upstream que falla <see cref="MaxFails"/> conexiones en <see cref="FailDuration"/> deja de
/// recibir tráfico durante ese tiempo.
/// </summary>
public record CaddyPassiveHealthChecks
{
    [JsonPropertyName("fail_duration")]
    public string FailDuration { get; init; } = "10s";

    [JsonPropertyName("max_fails")]
    public int MaxFails { get; init; } = 1;
}

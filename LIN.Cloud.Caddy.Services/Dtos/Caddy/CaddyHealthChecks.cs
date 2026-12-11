using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

/// <summary>
/// Health checks del reverse_proxy de Caddy.
/// </summary>
public class CaddyHealthChecks
{
    [JsonPropertyName("passive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaddyPassiveHealthChecks? Passive { get; set; }
}

/// <summary>
/// Health check pasivo: un upstream que falla <see cref="MaxFails"/> conexiones en <see cref="FailDuration"/> deja de
/// recibir tráfico durante ese tiempo.
/// </summary>
public class CaddyPassiveHealthChecks
{
    [JsonPropertyName("fail_duration")]
    public string FailDuration { get; set; } = "10s";

    [JsonPropertyName("max_fails")]
    public int MaxFails { get; set; } = 1;
}

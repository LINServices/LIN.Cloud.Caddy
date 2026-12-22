using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

/// <summary>
/// Health checks del reverse_proxy de Caddy.
/// </summary>
public record CaddyHealthChecks
{
    [JsonPropertyName("passive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaddyPassiveHealthChecks? Passive { get; init; }
}

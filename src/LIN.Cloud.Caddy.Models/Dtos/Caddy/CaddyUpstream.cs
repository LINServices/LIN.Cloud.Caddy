using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyUpstream
{
    [JsonPropertyName("dial")]
    public string Dial { get; init; } = string.Empty;
}

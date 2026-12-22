using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyTcpUpstream
{
    [JsonPropertyName("dial")]
    public List<string> Dial { get; init; } = [];
}

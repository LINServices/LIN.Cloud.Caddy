using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyMatch
{
    [JsonPropertyName("host")]
    public List<string> Host { get; init; } = [];
}

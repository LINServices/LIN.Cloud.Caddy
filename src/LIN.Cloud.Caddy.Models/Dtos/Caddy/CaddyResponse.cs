using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyResponse
{
    [JsonPropertyName("set")]
    public Dictionary<string, List<string>> Set { get; init; } = [];

    [JsonPropertyName("delete")]
    public List<string> Delete { get; init; } = [];

    [JsonPropertyName("deferred")]
    public bool Deferred { get; init; }
}

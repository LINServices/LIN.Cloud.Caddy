using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyRoute
{
    [JsonPropertyName("@id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("match")]
    public List<CaddyMatch> Match { get; init; } = [];

    [JsonPropertyName("handle")]
    public List<CaddyHandle> Handle { get; init; } = [];
}

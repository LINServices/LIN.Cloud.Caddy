using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyRoute
{
    [JsonPropertyName("@id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("match")]
    public List<CaddyMatch> Match { get; set; } = [];

    [JsonPropertyName("handle")]
    public List<CaddyHandle> Handle { get; set; } = [];
}

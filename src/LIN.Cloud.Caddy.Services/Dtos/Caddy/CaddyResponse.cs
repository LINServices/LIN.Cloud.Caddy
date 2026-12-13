using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyResponse
{
    [JsonPropertyName("set")]
    public Dictionary<string, List<string>> Set { get; set; } = [];

    [JsonPropertyName("delete")]
    public List<string> Delete { get; set; } = [];

    [JsonPropertyName("deferred")]
    public bool Deferred { get; set; }
}

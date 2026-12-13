using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyMatch
{
    [JsonPropertyName("host")]
    public List<string> Host { get; set; } = [];
}

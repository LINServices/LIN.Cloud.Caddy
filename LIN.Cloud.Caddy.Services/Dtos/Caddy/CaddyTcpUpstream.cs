using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyTcpUpstream
{
    [JsonPropertyName("dial")]
    public List<string> Dial { get; set; } = [];
}

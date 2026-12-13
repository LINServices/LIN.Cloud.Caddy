using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyUpstream
{
    [JsonPropertyName("dial")]
    public string Dial { get; set; } = string.Empty;
}

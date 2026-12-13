using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyTcpTlsMatch
{
    [JsonPropertyName("sni")]
    public List<string> Sni { get; set; } = [];
}

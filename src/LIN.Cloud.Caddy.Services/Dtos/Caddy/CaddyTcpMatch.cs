using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyTcpMatch
{
    [JsonPropertyName("tls")]
    public CaddyTcpTlsMatch Tls { get; set; } = new();
}

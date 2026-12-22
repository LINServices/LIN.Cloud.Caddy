using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyTcpMatch
{
    [JsonPropertyName("tls")]
    public CaddyTcpTlsMatch Tls { get; init; } = new();
}

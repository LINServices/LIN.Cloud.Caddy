using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyTcpTlsMatch
{
    [JsonPropertyName("sni")]
    public List<string> Sni { get; init; } = [];
}

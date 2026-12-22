using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

// Server del módulo layer4 (caddy-l4) de Caddy.
public record CaddyTcpServer
{
    [JsonPropertyName("listen")]
    public List<string> Listen { get; init; } = [];

    [JsonPropertyName("routes")]
    public List<CaddyTcpRoute> Routes { get; init; } = [];
}

using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

// Server del módulo layer4 (caddy-l4) de Caddy.
public class CaddyTcpServer
{
    [JsonPropertyName("listen")]
    public List<string> Listen { get; set; } = [];

    [JsonPropertyName("routes")]
    public List<CaddyTcpRoute> Routes { get; set; } = [];
}

using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyTcpHandle
{
    [JsonPropertyName("handler")]
    public string Handler { get; init; } = "proxy";

    [JsonPropertyName("upstreams")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpUpstream>? Upstreams { get; init; }

    // Destino "host:puerto" del handler mysql_proxy (módulo caddy-l4-mysql).
    [JsonPropertyName("dial")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Dial { get; init; }

    // Versión de PROXY protocol ("v1" o "v2") que el handler proxy envía al destino; null = no enviarla.
    [JsonPropertyName("proxy_protocol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProxyProtocol { get; init; }

    [JsonPropertyName("connection_policies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpConnectionPolicy>? ConnectionPolicies { get; init; }
}

using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyTcpHandle
{
    [JsonPropertyName("handler")]
    public string Handler { get; set; } = "proxy";

    [JsonPropertyName("upstreams")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpUpstream>? Upstreams { get; set; }

    // Destino "host:puerto" del handler mysql_proxy (módulo caddy-l4-mysql).
    [JsonPropertyName("dial")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Dial { get; set; }

    // Versión de PROXY protocol ("v1" o "v2") que el handler proxy envía al destino; null = no enviarla.
    [JsonPropertyName("proxy_protocol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProxyProtocol { get; set; }

    [JsonPropertyName("connection_policies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpConnectionPolicy>? ConnectionPolicies { get; set; }
}

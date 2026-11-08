using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Models;

/// <summary>
/// Server del módulo layer4 (caddy-l4) de Caddy.
/// </summary>
public class CaddyTcpServer
{
    [JsonPropertyName("listen")]
    public List<string> Listen { get; set; } = new();

    [JsonPropertyName("routes")]
    public List<CaddyTcpRoute> Routes { get; set; } = new();
}

public class CaddyTcpRoute
{
    [JsonPropertyName("match")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpMatch>? Match { get; set; }

    [JsonPropertyName("handle")]
    public List<CaddyTcpHandle> Handle { get; set; } = new();
}

public class CaddyTcpMatch
{
    [JsonPropertyName("tls")]
    public CaddyTcpTlsMatch Tls { get; set; } = new();
}

public class CaddyTcpTlsMatch
{
    [JsonPropertyName("sni")]
    public List<string> Sni { get; set; } = new();
}

public class CaddyTcpHandle
{
    [JsonPropertyName("handler")]
    public string Handler { get; set; } = "proxy";

    [JsonPropertyName("upstreams")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpUpstream>? Upstreams { get; set; }

    /// <summary>
    /// Destino "host:puerto" del handler mysql_proxy (módulo caddy-l4-mysql).
    /// </summary>
    [JsonPropertyName("dial")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Dial { get; set; }

    /// <summary>
    /// Versión de PROXY protocol ("v1" o "v2") que el handler proxy envía al destino; null = no enviarla.
    /// </summary>
    [JsonPropertyName("proxy_protocol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProxyProtocol { get; set; }

    [JsonPropertyName("connection_policies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpConnectionPolicy>? ConnectionPolicies { get; set; }
}

public class CaddyTcpConnectionPolicy
{
    [JsonPropertyName("alpn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Alpn { get; set; }
}

public class CaddyTcpUpstream
{
    [JsonPropertyName("dial")]
    public List<string> Dial { get; set; } = new();
}

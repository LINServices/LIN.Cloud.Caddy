using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyHandle
{
    [JsonPropertyName("handler")]
    public string Handler { get; set; } = string.Empty;

    [JsonPropertyName("response")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaddyResponse? Response { get; set; }

    [JsonPropertyName("upstreams")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyUpstream>? Upstreams { get; set; }

    [JsonPropertyName("load_balancing")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaddyLoadBalancing? LoadBalancing { get; set; }

    [JsonPropertyName("health_checks")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaddyHealthChecks? HealthChecks { get; set; }

    [JsonPropertyName("headers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaddyHeaders? Headers { get; set; }

    [JsonPropertyName("routes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyRoute>? Routes { get; set; }
}

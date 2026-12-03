using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyTcpRoute
{
    [JsonPropertyName("match")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpMatch>? Match { get; set; }

    [JsonPropertyName("handle")]
    public List<CaddyTcpHandle> Handle { get; set; } = [];
}

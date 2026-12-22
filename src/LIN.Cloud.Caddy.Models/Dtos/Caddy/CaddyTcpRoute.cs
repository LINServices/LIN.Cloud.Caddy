using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyTcpRoute
{
    [JsonPropertyName("match")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CaddyTcpMatch>? Match { get; init; }

    [JsonPropertyName("handle")]
    public List<CaddyTcpHandle> Handle { get; init; } = [];
}

using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyHeaderAction
{
    [JsonPropertyName("set")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<string>>? Set { get; init; }

    [JsonPropertyName("delete")]
    public List<string> Delete { get; init; } = [];
}

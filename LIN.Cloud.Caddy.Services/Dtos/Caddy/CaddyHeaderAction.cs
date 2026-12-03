using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyHeaderAction
{
    [JsonPropertyName("set")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<string>>? Set { get; set; }

    [JsonPropertyName("delete")]
    public List<string> Delete { get; set; } = [];
}

using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

public record CaddyHeaders
{
    [JsonPropertyName("request")]
    public CaddyHeaderAction? Request { get; init; }

    [JsonPropertyName("response")]
    public CaddyHeaderAction? Response { get; init; }
}

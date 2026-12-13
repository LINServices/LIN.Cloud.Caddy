using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Services.Dtos.Caddy;

public class CaddyHeaders
{
    [JsonPropertyName("request")]
    public CaddyHeaderAction? Request { get; set; }

    [JsonPropertyName("response")]
    public CaddyHeaderAction? Response { get; set; }
}

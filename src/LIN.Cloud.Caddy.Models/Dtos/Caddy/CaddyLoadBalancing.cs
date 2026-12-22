using System.Text.Json.Serialization;

namespace LIN.Cloud.Caddy.Models.Dtos.Caddy;

/// <summary>
/// Reintentos del reverse_proxy de Caddy: si no puede conectar con un upstream, lo reintenta (en otro upstream si hay
/// varios) durante <see cref="TryDuration"/> en lugar de responder 502 al instante. Caddy solo reintenta peticiones
/// no idempotentes cuando la conexión no llegó a establecerse, así que no duplica peticiones ya enviadas.
/// </summary>
public record CaddyLoadBalancing
{
    [JsonPropertyName("try_duration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TryDuration { get; init; }

    [JsonPropertyName("try_interval")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TryInterval { get; init; }
}

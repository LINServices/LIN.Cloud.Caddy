namespace LIN.Cloud.Caddy.Dtos.Requests;

public record KeyGenerationRequest
{
    public string Description { get; init; } = string.Empty;
}

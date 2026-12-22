namespace LIN.Cloud.Caddy.Models.Dtos.ApiKeys.Requests;

public record KeyGenerationRequest
{
    public string Description { get; init; } = string.Empty;
}

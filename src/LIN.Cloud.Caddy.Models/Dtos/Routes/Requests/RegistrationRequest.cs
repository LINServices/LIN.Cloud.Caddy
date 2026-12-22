namespace LIN.Cloud.Caddy.Models.Dtos.Routes.Requests;

public record RegistrationRequest(string Id, string Host, int Port, string Target = "127.0.0.1", bool IsActive = true, string? Owner = null);

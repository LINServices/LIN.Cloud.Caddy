using Microsoft.AspNetCore.Authentication;

namespace LIN.Cloud.Caddy.Presentation.Options;

/// <summary>
/// Opciones para la autenticación basada en API Key.
/// </summary>
public class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
{
    public const string DefaultScheme = "ApiKey";
    public const string DefaultHeaderName = "X-API-KEY";

    /// <summary>
    /// Nombre del encabezado HTTP que contiene la API Key.
    /// </summary>
    public string HeaderName { get; set; } = DefaultHeaderName;

    /// <summary>
    /// Master Key permitida (configurada en la aplicación).
    /// </summary>
    public string? ApiKey { get; set; }
}

using System.Security.Claims;
using System.Text.Encodings.Web;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LIN.Cloud.Caddy.Authentication;

/// <summary>
/// Valida la API Key contra la 'Master Key' estática o contra las claves registradas en la base de datos.
/// </summary>
public class ApiKeyAuthenticationHandler(IOptionsMonitor<ApiKeyAuthenticationOptions> options, ILoggerFactory logger, UrlEncoder encoder, IApiKeyRepository apiKeyRepo) : AuthenticationHandler<ApiKeyAuthenticationOptions>(options, logger, encoder)
{
    private const string ValidationUnavailableKey = "ApiKeyValidationUnavailable";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Options.HeaderName, out var apiKeyHeaderValues))
            return AuthenticateResult.NoResult();

        var providedApiKey = apiKeyHeaderValues.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(providedApiKey))
            return AuthenticateResult.NoResult();

        if (!string.IsNullOrEmpty(Options.ApiKey) && Options.ApiKey == providedApiKey)
        {
            Claim[] masterClaims =
            [
                new(ClaimTypes.Name, "Master Administrator"),
                new(ClaimTypes.Role, "Admin"),
                new("auth_type", "master_key")
            ];

            return AuthenticateResult.Success(CreateTicket(masterClaims));
        }

        ApiKeyEntity? keyEntity;
        try
        {
            keyEntity = await apiKeyRepo.GetByKeyAsync(providedApiKey);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error crítico al validar la API Key en la base de datos.");
            Context.Items[ValidationUnavailableKey] = true;
            return AuthenticateResult.Fail("Error interno al validar la clave de seguridad.");
        }

        if (keyEntity is not { IsActive: true })
            return AuthenticateResult.Fail("Invalid or inactive API Key.");

        Claim[] claims =
        [
            new(ClaimTypes.Name, keyEntity.Description),
            new(ClaimTypes.Role, "User"),
            new("key_description", keyEntity.Description),
            new("auth_type", "database_key")
        ];

        return AuthenticateResult.Success(CreateTicket(claims));
    }

    // Si la clave no se pudo validar porque la base de datos no respondió, se responde 503 (temporal)
    // en lugar de 401: así los clientes que reintentan (p. ej. el agente de telemetría) no descartan datos.
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (!Context.Items.ContainsKey(ValidationUnavailableKey))
            return base.HandleChallengeAsync(properties);

        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        Response.Headers.RetryAfter = "30";
        return Task.CompletedTask;
    }

    private AuthenticationTicket CreateTicket(Claim[] claims)
    {
        var identity = new ClaimsIdentity(claims, Options.Scheme);
        return new AuthenticationTicket(new ClaimsPrincipal(identity), Options.Scheme);
    }
}

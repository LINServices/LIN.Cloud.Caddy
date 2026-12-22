using System.Security.Claims;
using System.Text.Encodings.Web;
using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Presentation.Options;
using LIN.Cloud.Caddy.Services.Services.ApiKeys;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LIN.Cloud.Caddy.Presentation.Authentication;

// Valida la API Key contra la Master Key de la configuración o contra las claves registradas en la base de datos.
internal class ApiKeyAuthenticationHandler(IOptionsMonitor<ApiKeyAuthenticationOptions> options, ILoggerFactory logger, UrlEncoder encoder, IApiKeyService apiKeyService) : AuthenticationHandler<ApiKeyAuthenticationOptions>(options, logger, encoder)
{
    private const string ValidationUnavailableKey = "ApiKeyValidationUnavailable";
    private const string RetryAfterSeconds = "30";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var providedKey = Request.Headers[Options.HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(providedKey))
            return AuthenticateResult.NoResult();

        if (providedKey == Options.ApiKey)
            return AuthenticateMasterKey();

        return await AuthenticateRegisteredKeyAsync(providedKey);
    }

    // Si la clave no se pudo validar porque la base de datos no respondió, se responde 503 (temporal)
    // en lugar de 401: así los clientes que reintentan (p. ej. el agente de telemetría) no descartan datos.
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (!Context.Items.ContainsKey(ValidationUnavailableKey))
            return base.HandleChallengeAsync(properties);

        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        Response.Headers.RetryAfter = RetryAfterSeconds;
        return Task.CompletedTask;
    }

    private async Task<AuthenticateResult> AuthenticateRegisteredKeyAsync(string providedKey)
    {
        try
        {
            var apiKey = await apiKeyService.GetActiveKeyAsync(providedKey);
            return AuthenticateRegisteredKey(apiKey);
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            Logger.LogError(ex, "Could not validate the API Key against the database");
            Context.Items[ValidationUnavailableKey] = true;
            return AuthenticateResult.Fail("Internal error while validating the API Key.");
        }
    }

    private AuthenticateResult AuthenticateRegisteredKey(ApiKeyEntity? apiKey)
    {
        if (apiKey is null)
            return AuthenticateResult.Fail("Invalid or inactive API Key.");

        return Authenticated(
        [
            new(ClaimTypes.Name, apiKey.Description),
            new(ClaimTypes.Role, "User"),
            new("key_description", apiKey.Description),
            new("auth_type", "database_key")
        ]);
    }

    private AuthenticateResult AuthenticateMasterKey()
    {
        return Authenticated(
        [
            new(ClaimTypes.Name, "Master Administrator"),
            new(ClaimTypes.Role, "Admin"),
            new("auth_type", "master_key")
        ]);
    }

    private AuthenticateResult Authenticated(Claim[] claims)
    {
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}

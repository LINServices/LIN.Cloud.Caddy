using LIN.Cloud.Caddy.Presentation.Authentication;
using LIN.Cloud.Caddy.Presentation.Options;

namespace LIN.Cloud.Caddy.Presentation.Extensions;

public static class AuthExtensions
{
    public static IServiceCollection AddAuthConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddAuthentication(ApiKeyAuthenticationOptions.DefaultScheme)
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationOptions.DefaultScheme, options => options.ApiKey = configuration["Authentication:MasterKey"] ?? "master-secret-key-2025");

        return services;
    }
}

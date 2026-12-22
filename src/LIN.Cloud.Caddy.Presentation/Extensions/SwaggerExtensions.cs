using LIN.Cloud.Caddy.Presentation.Options;
using Microsoft.OpenApi;

namespace LIN.Cloud.Caddy.Presentation.Extensions;

public static class SwaggerExtensions
{
    public static IServiceCollection AddSwaggerConfiguration(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "LIN Cloud Caddy Service", Version = "v1" });

            options.AddSecurityDefinition(ApiKeyAuthenticationOptions.DefaultScheme, new OpenApiSecurityScheme
            {
                Description = $"API Key authentication using the {ApiKeyAuthenticationOptions.DefaultHeaderName} header",
                Name = ApiKeyAuthenticationOptions.DefaultHeaderName,
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.ApiKey
            });

            // Sin este requisito Swagger UI no envía el header en las peticiones.
            options.AddSecurityRequirement(d => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(ApiKeyAuthenticationOptions.DefaultScheme, d)] = []
            });
        });

        return services;
    }
}

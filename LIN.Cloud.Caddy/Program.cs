using LIN.Cloud.Caddy.Background;
using LIN.Cloud.Caddy.Extensions;
using LIN.Cloud.Caddy.Persistence;
using LIN.Cloud.Caddy.Services;
using LIN.Cloud.Caddy.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Configuración de Swagger
builder.Services.AddSwaggerConfiguration();

// Configuración de Autenticación
builder.Services.AddAuthConfiguration(builder.Configuration);

// Registro de Persistencia
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string not found.");
builder.Services.AddPersistence(connectionString);

// Registro de Servicios
builder.Services.AddServices();

// Retención de la telemetría de Caddy
builder.Services.AddHostedService<TelemetryRetentionService>();

var app = builder.Build();

// Migración automática de la base de datos al iniciar
var defaultKey = builder.Configuration["Authentication:DefaultApiKey"] ?? "default-pro-key-2025";
await app.Services.InitializePersistence(defaultKey);

// Ejecutar el restore de Caddy al iniciar
using (var scope = app.Services.CreateScope())
{
    var routeService = scope.ServiceProvider.GetRequiredService<IRouteService>();
    await routeService.RestoreAll();

    var tcpRouteService = scope.ServiceProvider.GetRequiredService<ITcpRouteService>();
    await tcpRouteService.RestoreAll();

    // Telemetría: el restore solo hace /load si hay rutas; esto deja el log de accesos activo en todo caso.
    await scope.ServiceProvider.GetRequiredService<ICaddyService>().EnsureAccessLogging();
}

app.MapOpenApi();
app.UseSwagger();
app.UseSwaggerUI();

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
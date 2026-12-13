using LIN.Cloud.Caddy.Background;
using LIN.Cloud.Caddy.Extensions;
using LIN.Cloud.Caddy.Persistence.Extensions;
using LIN.Cloud.Caddy.Services.Extensions;
using LIN.Cloud.Caddy.Services.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSwaggerConfiguration();
builder.Services.AddAuthConfiguration(builder.Configuration);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string not found.");
builder.Services.AddPersistence(connectionString);
builder.Services.AddServices();
builder.Services.AddHostedService<TelemetryRetentionService>();
builder.Services.AddHostedService<RequestLogPathBackfillService>();
builder.Services.AddHostedService<RequestLogGeoBackfillService>();

var app = builder.Build();

// Crea o actualiza el esquema y registra la API Key inicial si aún no hay ninguna
var defaultKey = builder.Configuration["Authentication:DefaultApiKey"] ?? "default-pro-key-2025";
await app.Services.InitializePersistence(defaultKey);

// Abre la base GeoIP al arrancar para que una base ausente o dañada se avise en el log de inicio
_ = app.Services.GetRequiredService<IGeoLocator>().IsAvailable;

using (var scope = app.Services.CreateScope())
{
    var routeService = scope.ServiceProvider.GetRequiredService<IRouteService>();
    await routeService.RestoreAll();

    var tcpRouteService = scope.ServiceProvider.GetRequiredService<ITcpRouteService>();
    await tcpRouteService.RestoreAll();

    // El restore solo hace /load si hay rutas; esto deja el log de accesos activo en todo caso.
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

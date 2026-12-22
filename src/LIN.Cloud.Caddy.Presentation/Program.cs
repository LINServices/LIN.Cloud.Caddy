using LIN.Cloud.Caddy.Presentation.Extensions;
using LIN.Cloud.Caddy.Persistence.Extensions;
using LIN.Cloud.Caddy.Services.Extensions;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string not found.");

builder.Services
    .AddPersistence(connectionString)
    .AddServices()
    .AddPresentation(builder.Configuration);

var app = builder.Build();

await app.InitializeAsync();

app.MapOpenApi();
app.UseSwagger();
app.UseSwaggerUI();

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

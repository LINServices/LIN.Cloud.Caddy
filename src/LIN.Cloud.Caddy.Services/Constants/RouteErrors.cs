namespace LIN.Cloud.Caddy.Services.Constants;

// Códigos de error del registro de rutas; forman parte del contrato HTTP.
public static class RouteErrors
{
    // El host ya tiene una ruta con otro dueño (o una tiene dueño y la otra no).
    public const string HostOwnedByOther = "host_owned_by_other";

    // La ruta exige dueño (Id custom_*) o el upsert intentaba borrar un dueño existente.
    public const string OwnerRequired = "owner_required";
}

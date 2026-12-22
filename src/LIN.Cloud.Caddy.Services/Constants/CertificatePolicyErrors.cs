namespace LIN.Cloud.Caddy.Services.Constants;

// Códigos de error de las políticas de certificados; forman parte del contrato HTTP (7.4), salvo NotFound (404 sin cuerpo).
public static class CertificatePolicyErrors
{
    public const string InvalidPolicy = "invalid_policy";
    public const string SubjectOwnedByOther = "subject_owned_by_other";
    public const string CaddyRejected = "caddy_rejected";
    public const string DatabaseError = "database_error";
    public const string NotFound = "policy_not_found";
}

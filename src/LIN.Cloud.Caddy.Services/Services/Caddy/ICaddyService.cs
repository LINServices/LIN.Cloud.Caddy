using LIN.Cloud.Caddy.Models.Dtos.Caddy;
using LIN.Cloud.Caddy.Models.Entities;

namespace LIN.Cloud.Caddy.Services.Services.Caddy;

public interface ICaddyService
{
    /// <summary>
    /// Crea o reemplaza (por host) una ruta en la configuración de Caddy.
    /// </summary>
    /// <param name="route">El modelo de la ruta de Caddy a crear.</param>
    Task<bool> CreateRouteAsync(CaddyRoute route);

    /// <summary>
    /// Elimina de la configuración de Caddy la ruta que coincide con el host indicado.
    /// </summary>
    /// <param name="host">Host de la ruta a eliminar.</param>
    Task<bool> DeleteRouteAsync(string host);

    /// <summary>
    /// Carga una configuración completa en Caddy (reemplazo atómico) bajo el lock de rutas, conservando los servers TCP vigentes
    /// y reconstruyendo la app tls con la política 0 vigente y las políticas indicadas.
    /// </summary>
    /// <param name="routes">Lista de rutas a incluir en la configuración.</param>
    /// <param name="policies">Políticas de certificados persistidas.</param>
    Task<bool> LoadConfigAsync(List<CaddyRoute> routes, IReadOnlyList<CertificatePolicyEntity> policies);

    /// <summary>
    /// Asegura el logging de accesos de Caddy (telemetría) sin modificar las rutas.
    /// </summary>
    Task<bool> EnsureAccessLoggingAsync();

    /// <summary>
    /// Crea o reemplaza un server TCP (layer4) en Caddy.
    /// </summary>
    /// <param name="name">Nombre del server.</param>
    /// <param name="server">Configuración del server.</param>
    Task<bool> UpsertTcpServerAsync(string name, CaddyTcpServer server);

    /// <summary>
    /// Elimina un server TCP (layer4) de Caddy. Si no existe se considera exitoso.
    /// </summary>
    /// <param name="name">Nombre del server.</param>
    Task<bool> DeleteTcpServerAsync(string name);

    /// <summary>
    /// Reemplaza todos los servers TCP (layer4) de Caddy.
    /// </summary>
    /// <param name="servers">Servers indexados por nombre.</param>
    Task<bool> ReplaceTcpServersAsync(Dictionary<string, CaddyTcpServer> servers);

    /// <summary>
    /// Asegura que Caddy gestione un certificado automático para cada host indicado.
    /// </summary>
    /// <param name="hosts">Hosts que requieren certificado; los ya cubiertos por un comodín se omiten.</param>
    Task<bool> EnsureCertificateHostsAsync(IEnumerable<string> hosts);

    /// <summary>
    /// Reconstruye la app tls (hosts de plataforma vigentes + políticas) y la aplica con PATCH /config/apps/tls bajo el lock de rutas.
    /// </summary>
    /// <param name="policies">Políticas de certificados persistidas.</param>
    Task<bool> ApplyTlsAsync(IReadOnlyList<CertificatePolicyEntity> policies);

    /// <summary>
    /// Obtiene la versión actual de Caddy, o un texto descriptivo si no responde.
    /// </summary>
    Task<string> GetVersionAsync();
}

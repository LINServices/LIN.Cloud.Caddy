# LIN.Cloud.Caddy

Controlador inteligente para Caddy Server con persistencia en base de datos. Este proyecto permite gestionar rutas dinámicamente a través de una API segura, garantizando que la configuración se mantenga incluso después de reinicios.

## 🚀 Características

- **Gestión Dinámica de Rutas**: Registro y eliminación de rutas mediante API.
- **Persistencia Robusta**: Sincronización automática con SQL Server mediante EF Core.
- **Restauración Atómica**: Estrategia de "Intergalactic Restore" usando el endpoint `/load` de Caddy para reemplazos de configuración seguros.
- **Seguridad**: Autenticación basada en Master Key y API Keys.
- **Monitoreo de Versión**: Seguimiento de la versión del proyecto y de la instancia de Caddy conectada.

## 🛠️ Arquitectura

La solución está dividida en cuatro componentes principales:

- **`LIN.Cloud.Caddy`**: Capa de API Web y controladores.
- **`LIN.Cloud.Caddy.Persistence`**: Capa de acceso a datos (DbContext, Repositorios).
- **`LIN.Cloud.Caddy.Services`**: Lógica de negocio e integración directa con la API de Caddy.
- **`LIN.Cloud.Caddy.Test`**: Suite de pruebas unitarias para garantizar la estabilidad.

## ⚙️ Configuración

Asegúrate de configurar los siguientes valores en tu `appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Tu-Cadena-De-Conexión"
  },
  "Caddy": {
    "AdminBaseUrl": "http://127.0.0.1:2019"
  },
  "Authentication": {
    "MasterKey": "tu-clave-maestra",
    "DefaultApiKey": "tu-api-key-por-defecto"
  }
}
```

## 🚥 Endpoints Principales

- `POST /api/client/register`: Registra una nueva ruta (Host + Puerto).
- `DELETE /api/client/remove/{id}`: Elimina una ruta por su ID.
- `POST /api/client/restore`: Sincroniza todas las rutas de la DB con Caddy.
- `GET /api/client/version`: Obtiene la versión del proyecto y de Caddy.

### Dueño de las rutas (`Owner`)

`POST /api/client/register` acepta un campo opcional `Owner` (cadena de hasta 200 caracteres, por ejemplo `res:{appResourceId}`)
que se guarda en la columna `Routes.Owner`. Sirve para que nunca se mezclen en un mismo host upstreams de dueños distintos:

1. Un `Id` que empiece por `custom_` **exige** `Owner`; si no llega → `400 owner_required`.
2. Un re-registro (upsert por `Id`) sin `Owner` sobre una ruta que ya lo tiene → `400 owner_required`; el `Owner` se conserva.
3. Si el host ya tiene otra ruta (otro `Id`) con un `Owner` distinto, o una tiene `Owner` y la otra no → `400 host_owned_by_other`.
   Con el mismo `Owner` y otro `Id` (réplicas, swap) los upstreams se suman a la misma ruta.
4. Si la llamada a la API de Caddy falla después de guardar, la fila se revierte (se borra si era nueva o se restauran sus valores).
5. `PATCH /{id}/state` y `POST /restore` no comprueban el `Owner`: el invariante se garantiza al registrar.

En los casos 1-3 no se modifica ni la base de datos ni la configuración de Caddy. El cuerpo del 400 es el código en texto
(`host_owned_by_other` u `owner_required`); `LIN.Access.Caddy` lo traduce a `ResourceExist` e `InvalidParam`.
Las rutas sin `Owner` que no son `custom_` (dominios de plataforma) funcionan como siempre.
`Owner` vacío o en blanco se trata como `null`.

## 📊 Telemetría por host

Caddy escribe un access log JSON por solicitud (`Telemetry:AccessLogPath`, por defecto `/var/log/caddy/access.log`, con rotación).
Un agente [Vector](https://vector.dev) en el servidor de Caddy lo envía a `POST /api/telemetry/ingest`
(lo instala `caddy-telemetry.sh` de `LIN.Cloud.Orchestrator/Nodes Configuration`, que pide la API key y envía a `http://127.0.0.1:7059`). Si la API está caída, los eventos quedan en el archivo y en el búfer de
Vector y se entregan cuando vuelve; la API deduplica, así que los reenvíos no cuentan doble.

Consultas (requieren `X-API-KEY`; fechas en UTC; sin `from`/`to` = últimas 24 h):

- `GET /api/telemetry/hosts`: resumen por host (total, 2xx/3xx/4xx/5xx, latencia promedio y máxima, bytes).
- `GET /api/telemetry/summary?host=app.com&host=www.app.com`: resumen de uno o varios hosts **agrupados como uno solo**.
- `GET /api/telemetry/timeline?host=...&interval=5m`: serie temporal agrupada (`1m`, `5m`, `1h`, `1d`...).
- `GET /api/telemetry/status?host=...`: respuestas por código de estado, agrupadas.

`host` se repite o se separa por comas (máximo 100). También se puede usar la forma por ruta:
`/api/telemetry/hosts/{host}`, `/hosts/{host}/timeline` y `/hosts/{host}/status`, donde `{host}` es uno o varios hosts separados por coma.

Los registros con más de `Telemetry:RetentionDays` días (por defecto 30) se eliminan automáticamente.

## 🧪 Pruebas

Para ejecutar las pruebas unitarias:

```powershell
dotnet test
```

## 👨‍💻 Autor

- **Alexander Giraldo** - *LIN Cloud Lake*

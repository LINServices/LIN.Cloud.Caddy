# LIN.Cloud.Caddy

Controlador inteligente para Caddy Server con persistencia en base de datos. Este proyecto permite gestionar rutas dinámicamente a través de una API segura, garantizando que la configuración se mantenga incluso después de reinicios.

## 🚀 Características

- **Gestión Dinámica de Rutas**: Registro y eliminación de rutas mediante API.
- **Persistencia Robusta**: Sincronización automática con SQL Server mediante EF Core.
- **Restauración Atómica**: Estrategia de "Intergalactic Restore" usando el endpoint `/load` de Caddy para reemplazos de configuración seguros.
- **Seguridad**: Autenticación basada en Master Key y API Keys.
- **Monitoreo de Versión**: Seguimiento de la versión del proyecto y de la instancia de Caddy conectada.

## 🛠️ Arquitectura

La solución está dividida en seis componentes principales, ubicados en la carpeta `src/`:

- **`LIN.Cloud.Caddy.Presentation`**: Capa de API Web y controladores (publica `LIN.Cloud.Caddy.dll`).
- **`LIN.Cloud.Caddy.Extensions`**: Métodos de extensión compartidos entre capas.
- **`LIN.Cloud.Caddy.Models`**: Entidades, DTOs, enums y `Result<T>`, compartidos por el resto de proyectos.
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

### Solicitudes por ruta (`GET /api/Telemetry/routes`)

Devuelve las solicitudes de uno o varios hosts **agrupados como uno solo**, desglosadas por **método y ruta**
(`GET /a` y `POST /a` son filas distintas). Requiere `X-API-KEY` (cualquier rol); sin key o con una key inválida → `401`.

Parámetros (query):

| Parámetro | Obligatorio | Descripción |
|-----------|-------------|-------------|
| `host` | Sí | Se repite o se separa por comas (de 1 a 100). |
| `from`, `to` | No | ISO 8601; sin zona se interpretan como UTC. Rango `[from, to)`. Sin ellos, últimas 24 h. Máximo 31 días. |
| `search` | No | Texto que debe **contener** la ruta (máximo 200 caracteres). Sin comodines: `%`, `_` y `[` se buscan literalmente. En blanco = sin filtro. |
| `top` | No | Cantidad máxima de rutas, de 1 a 500 (por defecto 100). |

Respuesta `200`: lista JSON (camelCase) con `method`, `path`, `total`, `status4xx`, `status5xx`, `avgDurationMs`,
`p95DurationMs` y `maxDurationMs`, ordenada por `total` descendente (y luego por `path` y `method`).
Si no hubo solicitudes en el rango devuelve una lista vacía (`[]`). El `p95` es **aproximado** (`APPROX_PERCENTILE_CONT(0.95)`).

Errores `400` (cuerpo en texto):

- Sin `host` o más de 100 hosts: el mismo mensaje de validación de hosts que el resto de consultas.
- `'from' must be earlier than 'to'.`
- `The range cannot exceed 31 days.`
- `'top' must be between 1 and 500.`
- `'search' allows at most 200 characters.`

```bash
curl -H "X-API-KEY: <key>" "http://proxy.linplatform.com/api/Telemetry/routes?host=tienda.linapps.xyz&from=2026-11-01T00:00:00Z&to=2026-11-15T00:00:00Z"
```

**Normalización de la ruta.** Cada solicitud guarda su ruta normalizada, calculada a partir del `uri` del access log:

1. Se quitan la query string y el fragmento (desde el primer `?` o `#`). En blanco → `/`.
2. En la forma absoluta (`http://` o `https://`) se descarta el esquema y el host; sin ruta → `/`.
3. Se asegura la `/` inicial, se colapsan las barras repetidas y se quita la barra final.
4. Se sustituye por `{id}` cada segmento que sea: solo dígitos; un GUID (formatos D, N, B, P); solo hexadecimal con 16 o más
   caracteres; o de 32 o más caracteres `[A-Za-z0-9_-]` con al menos un dígito.
5. Se conservan mayúsculas/minúsculas y el escapado `%xx`; el resultado se trunca a 512 caracteres.

| `uri` | Ruta |
|-------|------|
| `/api/x?y=1` | `/api/x` |
| `/users/123/orders/456` | `/users/{id}/orders/{id}` |
| `/files/3f2504e0-4f89-11d3-9a0c-0305e82c3301` | `/files/{id}` |
| `/blob/a1b2c3d4e5f60718` | `/blob/{id}` |
| `/about/` | `/about` |
| `//a//b` | `/a/b` |
| `/v2/products` | `/v2/products` |
| `/2024/report` | `/{id}/report` |
| `https://x.com/a?b=1` | `/a` |
| `/Docs/Intro#top` | `/Docs/Intro` |

**Almacenamiento.** La ruta se guarda en la columna `RequestLogs.Path` (`nvarchar(512) NULL`), calculada al ingerir. Las consultas usan
el índice `IX_RequestLogs_Host_Timestamp_Route` en `(Host, Timestamp) INCLUDE (Path, Method, Status, DurationMs)`; el índice
`IX_RequestLogs_Host_Timestamp` se mantiene. Columna e índice se crean al arrancar con scripts idempotentes si la base ya existía.

**Relleno de filas anteriores.** Al arrancar, un servicio en segundo plano calcula la ruta de las filas con `Path` NULL
en lotes de 2000 filas, con una pausa de 200 ms entre lotes, y al terminar registra `Path backfill completed: N rows`.
Es de una sola pasada e idempotente: si Caddy se reinicia a mitad, la siguiente arrancada continúa con las que falten.
Mientras dura, las filas sin ruta no aparecen en `routes`.

### Solicitudes por país (`GET /api/Telemetry/countries`)

Devuelve las solicitudes de uno o varios hosts **agrupados como uno solo**, contadas por **país** (ISO 3166-1 alfa-2).
Requiere `X-API-KEY` (cualquier rol); sin key o con una key inválida → `401`. Nunca devuelve IP, región ni ciudad.

Parámetros (query):

| Parámetro | Obligatorio | Descripción |
|-----------|-------------|-------------|
| `host` | Sí | Se repite o se separa por comas (de 1 a 100). |
| `from`, `to` | No | ISO 8601; sin zona se interpretan como UTC. Rango `[from, to)`. Sin ellos, últimas 24 h; sin `from`, `to - 24 h`. Máximo 31 días. |

Respuesta `200`: lista JSON (camelCase) con `country` y `total`, con **todos** los grupos, ordenada por `total` descendente
(y luego por `country`). Si no hubo solicitudes en el rango devuelve una lista vacía (`[]`).

| `country` | Significado |
|-----------|-------------|
| `"CO"`, `"US"`… | País de la IP del cliente, en mayúsculas. |
| `"ZZ"` | Procesada pero **sin ubicación**: IP privada, loopback, inválida o que no está en la base GeoLite2. |
| `null` | **Aún sin procesar**: filas anteriores que el relleno todavía no ha visto, o ingeridas mientras la base GeoIP no estaba disponible. |

```json
[
  { "country": "CO", "total": 1234 },
  { "country": "US", "total": 310 },
  { "country": "ZZ", "total": 12 }
]
```

Errores `400` (cuerpo en texto):

- Sin `host` o más de 100 hosts: el mismo mensaje de validación de hosts que el resto de consultas.
- `'from' must be earlier than 'to'.`
- `The range cannot exceed 31 days.`

```bash
curl -H "X-API-KEY: …" "http://proxy.linplatform.com/api/Telemetry/countries?host=tienda.linapps.xyz&from=2026-11-01T00:00:00Z&to=2026-11-15T00:00:00Z"
```

**Geolocalización.** Al ingerir, cada solicitud se ubica por su IP (`client_ip`) con la base local GeoLite2-City de MaxMind,
sin llamadas externas; en un mismo lote cada IP distinta se resuelve una sola vez. Se guardan `Country` (`char(2) NULL`),
`Region` y `City` (`nvarchar(128) NULL`, en inglés) en `RequestLogs`, con la misma retención que el resto de la fila.
Región y ciudad se guardan para más adelante y no se exponen. Las consultas usan el índice `IX_RequestLogs_Host_Timestamp_Geo`
en `(Host, Timestamp) INCLUDE (Country)`; columnas e índice se crean al arrancar con scripts idempotentes si la base ya existía.

**Base GeoLite2.** La base vive en la carpeta `geoip/` de la raíz del repo (`GeoLite2-City.mmdb`, `COPYRIGHT.txt` y `LICENSE.txt`),
versionada en git. El csproj de la API la copia a la salida y al publish como `geoip/GeoLite2-City.mmdb`. La ruta se configura con:

```json
{
  "GeoIp": {
    "CityDatabasePath": "geoip/GeoLite2-City.mmdb"
  }
}
```

Es el valor por defecto; una ruta relativa se resuelve desde la carpeta del ejecutable. Al arrancar, la API abre la base y registra
`GeoIP database loaded: <ruta> (<fecha de compilación>)`. Si el archivo falta o está dañado registra la advertencia
`Could not open the GeoIP database <ruta>; geolocation is disabled` y sigue funcionando: la ingesta guarda las tres
columnas en `NULL` y `countries` devuelve esas filas como `country: null`.

**Actualización.** El workflow `.github/workflows/GeoLite2-Update.yml` («GeoLite2 - Update database») corre cada sábado
a las 08:00 UTC y también se puede lanzar a mano (`workflow_dispatch`). Descarga la base, verifica su SHA-256 y, si cambió,
commitea la carpeta `geoip/` en `main` como `github-actions[bot]`. Necesita los secretos del repo `MAXMIND_ACCOUNT_ID` y
`MAXMIND_LICENSE_KEY` (Settings → Secrets and variables → Actions). **No despliega**: la base nueva llega a Caddy con el siguiente
despliegue manual (`publish.ps1`).

**Relleno de filas anteriores.** Al arrancar, un servicio en segundo plano ubica las filas con `Country` NULL, las más recientes
primero, en lotes de 2000 filas con una pausa de 200 ms entre lotes, y al terminar registra `Location backfill completed: N rows`.
Si la base GeoIP no está disponible registra `Location backfill skipped: GeoIP database not available` y no hace nada; cuando la base
vuelva, la siguiente arrancada procesa las pendientes. Es de una sola pasada e idempotente: si Caddy se reinicia a mitad, continúa
con las que falten. Mientras dura, las filas pendientes aparecen como `country: null`.

**Atribución.** Este producto incluye datos GeoLite2 creados por MaxMind, disponibles en [https://www.maxmind.com](https://www.maxmind.com).
Su uso se rige por la licencia GeoLite2 (`geoip/LICENSE.txt`), que exige esta atribución y mantener la base actualizada.

## 🧪 Pruebas

Para ejecutar las pruebas unitarias:

```powershell
dotnet test
```

## 👨‍💻 Autor

- **Alexander Giraldo** - *LIN Cloud Lake*

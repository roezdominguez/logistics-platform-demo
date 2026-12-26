# LogiFlow · plataforma logística distribuida (demo)

[![CI](https://github.com/roezdominguez/logistics-platform-demo/actions/workflows/ci.yml/badge.svg)](https://github.com/roezdominguez/logistics-platform-demo/actions/workflows/ci.yml)
![.NET 9](https://img.shields.io/badge/.NET-9-512BD4)
![Java 17](https://img.shields.io/badge/Java-17%20·%20Tomcat%2010-orange)
![SQL Server](https://img.shields.io/badge/SQL%20Server-2022-CC2927)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-336791)
![Nginx](https://img.shields.io/badge/Nginx-balanceo-009639)

> **English summary.** A runnable, containerised replica of the architecture I designed and run in production for a
> logistics company: an Nginx load balancer in front of N stateless .NET API replicas (JWT with permission claims),
> a background job queue shared by all replicas through **atomic SQL Server claims with leases, heartbeats and
> fencing tokens**, an internal sync API, Java web apps on Tomcat that never touch a database (BFF pattern),
> SQL Server for business data and PostgreSQL for AI-agent conversations (OpenAI function calling with
> per-user authorization). One command brings it up; CI runs an end-to-end test against 3 replicas.

---

## Contexto

Trabajo como desarrollador en una empresa de logística, donde diseñé y mantengo su plataforma operativa:
APIs en .NET publicadas en un servidor AWS detrás de Nginx, aplicaciones web Java en Tomcat, apps Android
para choferes y depósito, integraciones con transportistas y un agente de IA que atiende consultas.

**El código de producción es privado.** Este repositorio es una reimplementación desde cero, con datos sintéticos
y sin integraciones reales, que reproduce la arquitectura y las decisiones técnicas para que se puedan
revisar y ejecutar.

## Arquitectura

```mermaid
flowchart LR
    B([Navegador]) --> N[Nginx<br/>least_conn · rate limit]
    N -->|/| W[Web · Tomcat 10<br/>JSP + BFF]
    W -->|/api con JWT de la sesión| N
    N -->|/api| A1[API externa #1]
    N -->|/api| A2[API externa #2]
    N -->|/api| A3[API externa #N]
    A1 & A2 & A3 -->|sync manual| I[API interna<br/>sincronización]
    A1 & A2 & A3 --> S[(SQL Server<br/>negocio + cola)]
    A1 & A2 & A3 --> P[(PostgreSQL<br/>conversaciones IA)]
    A1 & A2 & A3 -.->|function calling| O[[OpenAI]]
    I --> S
    I -.->|novedades| T[[Transportista simulado]]

    subgraph edge [red edge]
        W
    end
    subgraph data [red data]
        S
        P
    end
```

| Componente | Responsabilidad | Escala |
|---|---|---|
| **Nginx** | Punto de entrada único. Balancea `/api` entre réplicas (`least_conn`), detecta réplicas nuevas por DNS, limita intentos de login. | 1 |
| **API externa** (.NET 9) | Autenticación JWT, endpoints de negocio, agente IA. Cada réplica corre además workers que consumen la cola. | N (sin estado) |
| **API interna** (.NET 9) | Sincroniza con el transportista cada minuto o a pedido. No está publicada en Nginx y exige un secreto compartido. | 1 (planificador) |
| **Web** (Tomcat 10, JSP) | Interfaz de operación. Patrón BFF: el JWT vive en la sesión del servidor y el navegador solo tiene una cookie HttpOnly. | 1 |
| **SQL Server** | Usuarios, permisos, envíos, eventos y la cola de trabajos. | — |
| **PostgreSQL** | Historial de conversaciones del asistente. | — |

**Ninguna página tiene contacto con una base de datos:** la web está solo en la red `edge` de Docker,
así que no puede alcanzar SQL Server ni PostgreSQL aunque quisiera.

## Probarlo

Requisitos: Docker con Compose v2, 4 GB de RAM libres (SQL Server necesita 2 GB) y una CPU x86-64.

```bash
git clone https://github.com/roezdominguez/logistics-platform-demo.git
cd logistics-platform-demo
cp .env.example .env
docker compose up -d --build
```

Abrir <http://localhost:8080>. El primer arranque tarda 1–2 minutos mientras SQL Server se inicializa.

| Usuario | Contraseña | Alcance |
|---|---|---|
| `admin` | `Admin#2026` | Todos los depósitos y permisos |
| `operador` | `Operador#2026` | Depósito NORTE, sin sincronización manual |
| `consulta` | `Consulta#2026` | Depósito SUR, solo lectura |

Qué mirar:

1. **Trabajos → Encolar 100.** La tabla *Carga por réplica* muestra cómo las réplicas se reparten la cola, y
   los reintentos de los fallos simulados (10 %).
2. **Apagar una réplica en medio del procesamiento** con `docker kill logiflow-api-2`. Sus trabajos en curso
   vuelven a la cola cuando vence el lease (30 s) y los toma otra réplica.
3. **Escalar en caliente:** `docker compose up -d --scale api=5`. Nginx incorpora las réplicas nuevas sin reiniciarse.
4. **Asistente IA** con `operador`: “¿qué envíos están atrasados?” solo devuelve envíos de NORTE, porque el
   alcance se aplica en la herramienta, no en el prompt. Con `OPENAI_API_KEY` en `.env` usa el modelo real;
   sin clave, un modelo simulado que recorre el mismo circuito.
5. El pie de cada pantalla indica qué réplica atendió la última solicitud.

Para correr la prueba de punta a punta localmente: `bash scripts/smoke-test.sh`.

## Decisiones técnicas

### Cola compartida con claims (el problema que motivó este diseño)

En producción, los workers leían `WHERE Status = 'PENDING'` y después marcaban `PROCESSING`. Con una sola
instancia funcionaba; con dos, ambas podían leer la misma fila antes de que una la marcara, y un trabajo
(por ejemplo, responder un mensaje) se ejecutaba dos veces. La solución, en
[`02_job_claims.sql`](db/sqlserver/02_job_claims.sql) y [`JobWorker.cs`](src/ExternalApi/Jobs/JobWorker.cs):

- **Claim atómico** con `UPDATE` sobre un CTE con `UPDLOCK, READPAST, ROWLOCK`: cada réplica salta las filas
  que otra está tomando en lugar de esperarlas o duplicarlas.
- **Lease + heartbeat:** el claim vence. Si una réplica muere, otra recupera el trabajo; los trabajos largos
  renuevan el lease cada `lease/3`.
- **Fencing token:** cada claim genera un `ClaimToken`. Heartbeat y cierre exigen ese token, así que una réplica
  que perdió el lease (por una pausa larga o un corte de red) no puede pisar el resultado de la que lo retomó.
- **Reintentos con backoff exponencial** (5 s, 10 s, 20 s) y paso a `ERROR` al agotar los intentos.
- **Idempotencia** en el alta (`Idempotency-Key` + índice único filtrado), con manejo de la carrera entre dos altas simultáneas.

### Autenticación y autorización

- JWT firmado con HMAC y una clave compartida por todas las réplicas: cualquier réplica valida cualquier token,
  así que el balanceador no necesita afinidad de sesión.
- Los permisos viajan como claims `perm` y cada uno es una *policy* de ASP.NET. El claim `warehouse` limita
  los datos en las consultas SQL, no en la interfaz.
- Contraseñas con PBKDF2-SHA256 (100.000 iteraciones), comparación en tiempo constante y verificación contra un
  hash ficticio cuando el usuario no existe, para no revelar usuarios por tiempo de respuesta.
- SQL Server con un login de mínimo privilegio (`db_datareader`, `db_datawriter`, `EXECUTE`), nunca `sa`.

### Agente de IA con herramientas

- El modelo no accede a datos: pide herramientas, y [`AgentTools`](src/ExternalApi/Ai/AgentTools.cs) decide si
  el usuario tiene permiso y aplica su depósito. Solo se ofrecen al modelo las herramientas que el usuario
  puede usar, y se vuelve a validar al ejecutar.
- Las conversaciones van a PostgreSQL, separadas de los datos de negocio: tienen otro patrón de crecimiento y
  de retención, y cualquier réplica puede continuar cualquier conversación.
- Integración con OpenAI por HTTP, sin SDK, para dejar el contrato de *function calling* a la vista.

### Web en Tomcat con BFF

- El JavaScript llama a `/bff/*` y el servlet reenvía a `/api/*` agregando el JWT de la sesión. El token nunca
  llega al navegador, así que un XSS no puede robarlo.
- Lista blanca de rutas, protección CSRF por token, cookie `HttpOnly` + `SameSite=Strict`,
  CSP sin scripts inline y regeneración de la sesión al iniciar sesión.

## Estructura

```
├── docker-compose.yml        Stack completo: 7 servicios en 3 redes
├── nginx/nginx.conf          Balanceo, descubrimiento por DNS y rate limiting
├── db/
│   ├── sqlserver/            Esquema, procedimientos de claims, seguridad y datos demo
│   └── postgres/             Conversaciones del asistente
├── src/
│   ├── ExternalApi/          API escalable: auth, envíos, cola, agente IA
│   └── InternalApi/          Sincronización con el transportista
├── web/                      Aplicación Java (Servlets + JSP) para Tomcat
├── tests/LogiFlow.Tests/     Tests unitarios .NET (xUnit)
└── scripts/smoke-test.sh     Prueba de punta a punta que corre el CI
```

## Diferencias con producción

| En producción | En esta demo |
|---|---|
| Windows Server en AWS, Kestrel como servicios, Nginx para Windows | Contenedores Linux |
| Integraciones reales: Salesforce, transportistas, WhatsApp, Gmail | Transportista simulado |
| Varias webs en Tomcat (operación, gestión, paneles, chat en vivo) | Una sola web con las pantallas principales |
| WebSockets propios para chat en vivo y paneles | Sin WebSockets |
| Apps Android con Room y sincronización offline | Fuera del alcance de este repositorio |

## Licencia

[MIT](LICENSE) · Rodrigo Dominguez

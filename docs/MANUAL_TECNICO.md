# Manual técnico — Presencia (.NET 8)

Stack operativo: **ASP.NET Core 8 Web API**, **Entity Framework Core 8**, **SQL Server Express 2022**, **React/Vite**, **Nginx** y puentes biométricos (**Python/libfprint** en Docker y **C#/.NET 8** local con `Fleck`).

## Arquitectura Clean Architecture (`backend/SchoolAttendance.sln`)

```mermaid
flowchart LR
  R[React / Nginx :5173] -->|JWT Bearer / REST| A[SchoolAttendance.Api :3000]
  R -->|WebSocket token + Origin| B[Puente Biométrico :8080]
  B -->|X-Device-Token + HMAC-SHA256| A
  A --> App[Application\nServicios + DTOs + FluentValidation]
  App --> Dom[Domain\nEntidades + Políticas + Interfaces]
  App --> Inf[Infrastructure\nEF Core 8 + SPs + Crypto + SkiaSharp]
  Inf -->|Usuario SQL limitado school_app| S[SQL Server Express 2022 :1433]
```

## Patrones clave de .NET 8

- **Inyección de Dependencias nativa (`IServiceCollection`)**: `AddApplication()` registra `IClock` como `Singleton`, validadores de FluentValidation y servicios de negocio como `Scoped`; `AddInfrastructure()` registra criptografía, `JwtTokenService`, `SkiaPhotoNormalizer`, `SchoolAttendanceDbContext` y repositorios.
- **Middlewares personalizados**:
  - `GlobalExceptionMiddleware`: traduce `AppException`, errores de JSON (`400`), `SqlException` `2601`/`2627` (`409`) y excepciones no controladas (`500` seguro sin exponer trazas) a JSON `{ statusCode, message, traceId }`.
  - `SecurityHeadersMiddleware`: aplica `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cross-Origin-Resource-Policy: same-site` y `Cache-Control: no-store`.
- **Rate Limiting nativo (`AddRateLimiter`)**: límite global de 120 req/min y política `"login"` de 5 req/min (`429 Too Many Requests`).
- **Autorización por filtros (`ServiceFilterAttribute`)**:
  - `[AdminOnly]` (`AdminAuthFilter`): valida JWT `HS256`, consulta en SQL `active` y `tokenVersion`.
  - `[DeviceOnly]` (`DeviceAuthFilter`): valida `X-Device-Token` en tiempo constante y rechaza peticiones con cabecera `Origin`.
- **Swagger / OpenAPI**: habilitado en `Development` y opcionalmente en Docker mediante `ENABLE_SWAGGER=true` (solo en loopback `127.0.0.1:3000/swagger`) con esquema Bearer JWT.

## Datos, Migraciones EF Core y Stored Procedures

Las migraciones viven en `backend/src/SchoolAttendance.Infrastructure/Persistence/Migrations/` y cargan los 5 scripts `.sql` embebidos desde `backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/` mediante `SqlScriptLoader` (**fuente única de verdad** para EF Core y SQL Server):

1. `20261226000001_BaselineSchema` → ejecuta `01_Schema_Tables_Keys_Constraints.sql` (idempotente): crea tablas (`admin_users`, `school_config`, `employees`, `biometrics`, `attendance`, `enrollment_tickets`), `PK`/`FK`/`CHECK`/`UNIQUE`, `dbo.employee_code_sequence` y trigger `dbo.TR_employees_code_immutable`. Declarado en EF Core con `tb.HasTrigger("TR_employees_code_immutable")` para compatibilidad con SQL Server.
2. `20261226000002_AddReportingStoredProceduresAndIndexes` → ejecuta `02_Indexes_Reporting.sql` (índice de cobertura `IX_attendance_schoolDate_covering`) y los 3 procedimientos almacenados:
   - **`03_SP_Attendance_RegisterMark.sql` (`dbo.usp_Attendance_RegisterMark`)**: `SERIALIZABLE` + `UPDLOCK, ROWLOCK, HOLDLOCK` sobre `employees` y `HOLDLOCK` sobre `school_config`, `XACT_ABORT ON`, `TRY/CATCH`, idempotencia por `captureId`, intervalo mínimo y alternancia `IN`/`OUT`. Errores de negocio `51010–51013` mapeados a `403`/`409`.
   - **`04_SP_Reports_AttendanceSummaryByEmployee.sql` (`dbo.usp_Reports_AttendanceSummaryByEmployee`)**: agregación por empleado (`totalMarks`, `entries`, `exits`, `onTimeCount`, `lateCount`, `veryLateCount`, `earlyExitCount`, `totalDeviationMinutes`, `averageDeviationMinutes`).
   - **`05_SP_Reports_DailyPunctualityTrend.sql` (`dbo.usp_Reports_DailyPunctualityTrend`)**: serie diaria agrupada por `schoolDate`.

El inicializador (`dotnet SchoolAttendance.Api.dll --init-db`) ejecuta migraciones y otorga permisos de mínimos privilegios a `school_app`: `SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::dbo`.

## Seguridad e interoperabilidad criptográfica

- **Contraseñas**: `scrypt$<saltHex>$<hashHex>` (`BouncyCastle.Cryptography`, `N=16384, r=8, p=1, dkLen=64`) con comparación en tiempo constante (`CryptographicOperations.FixedTimeEquals`).
- **Fotos y plantillas biométricas**: `AES-256-GCM` nativo (`System.Security.Cryptography.AesGcm`) en formato `<iv12>.<tag16>.<cipher>` base64 con limpieza de memoria (`ZeroMemory`).
- **Evidencia biométrica**: `HMAC-SHA256` sobre `deviceId\nemployeeId\ncaptureId\ncapturedAt\nmode`, ventana `-5s..+60s`.
- **Imágenes**: `SkiaSharp` (MIT, sin dependencias de licencia comercial ni del SO en Linux) valida JPEG/PNG ≤ 2 MB, ≤ 20M px, 1 frame, aplica orientación EXIF, redimensiona a máximo `800x1000`, elimina metadatos (recodificando solo píxeles) y guarda JPEG calidad 82.

## Docker

- `docker/api.Dockerfile`: multi-stage `dotnet/sdk:8.0` → `dotnet/aspnet:8.0` ejecutando como usuario no-root `app`, con `--init-db` para `db-init` y `--healthcheck` para `api`.
- `docker/node.Dockerfile`: compila únicamente `frontend/` y lo sirve con `nginxinc/nginx-unprivileged:stable-alpine`.
- `docker-compose.linux.yml` + `docker-compose.desktop.yml`: permiten ejecutar todo el stack sin lector físico (`ALLOW_SIMULATION=false`).

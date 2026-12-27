# Presencia — Sistema Empresarial de Control de Asistencia Biométrica

[![CI](https://github.com/mchiroyl/presencia-biometric-attendance/actions/workflows/ci.yml/badge.svg)](https://github.com/mchiroyl/presencia-biometric-attendance/actions/workflows/ci.yml)

Sistema empresarial de control de asistencia biométrico construido con **ASP.NET Core 8 (Clean Architecture)**, **Entity Framework Core 8**, **Stored Procedures en SQL Server 2022**, **Docker** y frontend **React 19 + Vite**. Diseñado con enfoque en integridad transaccional, seguridad criptográfica, pruebas automatizadas y observabilidad operativa.

## Stack tecnológico

| Capa | Tecnología |
|---|---|
| **Backend API** | C# · .NET 8 · ASP.NET Core Web API · Clean Architecture · FluentValidation · Swagger/OpenAPI |
| **Acceso a datos** | Entity Framework Core 8 · SQL Server 2022 Express · T-SQL (Stored Procedures, Trigger, Sequence, Covering Index) |
| **Seguridad** | JWT HS256 · `X-Device-Token` · `HMAC-SHA256` · `AES-256-GCM` · `scrypt` (`BouncyCastle`) · Rate Limiting nativo |
| **Frontend Web** | React 19 · Vite 7 · Tailwind CSS 4 · Diseño responsivo accesible (WCAG AA) |
| **Puentes biométricos** | C# / .NET 8 (`Fleck` WebSocket) y Python / `libfprint` (Docker/Linux USB) |
| **Infraestructura y QA** | Docker Compose · Nginx unprivileged · GitHub Actions · xUnit · Vitest · Playwright E2E · `SkiaSharp` |

## Arquitectura

```mermaid
flowchart LR
    Web["React / Nginx (:5173)"] -- "JWT Bearer / REST" --> Api["ASP.NET Core 8 API (:3000)"]
    Web -- "WebSocket (token + Origin)" --> Bridge["Puente Biométrico (:8080)"]
    Bridge -- "X-Device-Token + HMAC-SHA256" --> Api
    Api -- "EF Core 8 + Stored Procedures" --> Sql[("SQL Server 2022 (:1433)")]
```

### Solución .NET 8 (`backend/Presencia.sln`)

| Proyecto | Responsabilidad |
|---|---|
| `Presencia.Domain` | Entidades, excepciones tipadas (`AppException`), interfaces de repositorio y políticas puras (`SchedulePolicy`, `AttendancePolicy`, `TemplateFormatValidator`). |
| `Presencia.Application` | Servicios de negocio (`AuthService`, `AdminService`, `AttendanceService`, `BiometricService`, `ReportService`), DTOs `camelCase` estrictos, validadores **FluentValidation** y registro DI (`AddApplication`). |
| `Presencia.Infrastructure` | `PresenciaDbContext` (EF Core 8), migraciones idempotentes, scripts `.sql` embebidos, criptografía interoperable, normalización de fotos (`SkiaSharp`) y `DatabaseInitializer`. |
| `Presencia.Api` | Controladores REST, middlewares (`GlobalExceptionMiddleware`, `SecurityHeadersMiddleware`), filtros (`[AdminOnly]`, `[DeviceOnly]`), Rate Limiting y **Swagger UI**. |
| `Presencia.UnitTests` | Pruebas unitarias **xUnit** de criptografía, políticas de horario, formatos biométricos, imágenes y servicios con fakes de DI. |
| `Presencia.IntegrationTests` | Pruebas de integración con `WebApplicationFactory<Program>` contra SQL Server 2022 real, incluyendo concurrencia y Stored Procedures. |

## Modelo de datos y Stored Procedures (SQL Server 2022)

Todo el T-SQL vive como **fuente única de verdad** en archivos `.sql` embebidos como recursos en EF Core 8 (`backend/src/Presencia.Infrastructure/Persistence/Sql/`), ejecutados automáticamente por `Database.MigrateAsync()` con historial en `dbo.__EFMigrationsHistory`:

- [01_Schema_Tables_Keys_Constraints.sql](backend/src/Presencia.Infrastructure/Persistence/Sql/01_Schema_Tables_Keys_Constraints.sql) — Tablas, llaves primarias (`PK`), foráneas (`FK` con `ON DELETE CASCADE` donde aplica), `CHECK`, `UNIQUE`, índices, `SEQUENCE` (`employee_code_sequence`) y `TRIGGER` (`TR_employees_code_immutable`).
- [02_Indexes_Reporting.sql](backend/src/Presencia.Infrastructure/Persistence/Sql/02_Indexes_Reporting.sql) — Índice de cobertura `IX_attendance_workDate_covering` con `INCLUDE`.
- [03_SP_Attendance_RegisterMark.sql](backend/src/Presencia.Infrastructure/Persistence/Sql/03_SP_Attendance_RegisterMark.sql) — Registro transaccional `SERIALIZABLE` con `UPDLOCK, ROWLOCK, HOLDLOCK`, `XACT_ABORT ON`, `TRY/CATCH`, idempotencia por `captureId`, intervalo mínimo y alternancia `IN`/`OUT`.
- [04_SP_Reports_AttendanceSummaryByEmployee.sql](backend/src/Presencia.Infrastructure/Persistence/Sql/04_SP_Reports_AttendanceSummaryByEmployee.sql) — Métricas consolidadas de asistencia y puntualidad por empleado en un rango de fechas.
- [05_SP_Reports_DailyPunctualityTrend.sql](backend/src/Presencia.Infrastructure/Persistence/Sql/05_SP_Reports_DailyPunctualityTrend.sql) — Tendencia diaria de asistencia, entradas a tiempo, llegadas tarde/muy tarde y salidas anticipadas.
- [06_Migrate_EnterpriseDomain.sql](backend/src/Presencia.Infrastructure/Persistence/Sql/06_Migrate_EnterpriseDomain.sql) — Migración idempotente no destructiva hacia el dominio corporativo (`organization_config` y `workDate`).

```mermaid
erDiagram
    EMPLOYEES ||--o| BIOMETRICS : "tiene plantilla (CASCADE)"
    EMPLOYEES ||--o{ ATTENDANCE : "registra marcajes"
    EMPLOYEES ||--o{ ENROLLMENT_TICKETS : "autoriza enrolamiento (CASCADE)"
    ADMIN_USERS ||--o{ ENROLLMENT_TICKETS : "emite ticket"

    ADMIN_USERS {
        uniqueidentifier id PK
        datetime2 createdAt
        nvarchar email UK
        nvarchar passwordHash
        bit active
        int tokenVersion
    }

    ORGANIZATION_CONFIG {
        int id PK
        nvarchar name
        nvarchar timeZone
    }

    EMPLOYEES {
        uniqueidentifier id PK
        datetime2 createdAt
        nvarchar code UK
        nvarchar fullName
        nvarchar position
        bit active
        nvarchar consentSignature
        datetime2 consentSignedAt
        nvarchar consentVersion
        nvarchar scheduledExit
        bit hasPhoto
        nvarchar encryptedPhoto
    }

    BIOMETRICS {
        uniqueidentifier id PK
        datetime2 createdAt
        uniqueidentifier employeeId FK,UK
        nvarchar encryptedFmd
        nvarchar format
        nvarchar mode
    }

    ATTENDANCE {
        uniqueidentifier id PK
        datetime2 createdAt
        bigint sequence UK
        uniqueidentifier employeeId FK
        uniqueidentifier captureId UK
        nvarchar deviceId
        datetime2 capturedAt
        date workDate
        nvarchar direction
        nvarchar mode
        nvarchar trafficLight
        nvarchar scheduledExit
        int deviationMinutes
    }

    ENROLLMENT_TICKETS {
        uniqueidentifier id PK
        datetime2 createdAt
        uniqueidentifier employeeId FK
        nvarchar tokenHash UK
        uniqueidentifier adminId FK
        int adminVersion
        datetime2 expiresAt
        datetime2 usedAt
    }
```

## Endpoints principales de la API

Documentación interactiva disponible en **Swagger UI** ([http://localhost:3000/swagger](http://localhost:3000/swagger)) y especificación OpenAPI en `/swagger/v1/swagger.json`.

| Método | Ruta | Autenticación | Descripción |
|---|---|---|---|
| `GET` | `/health` | Pública | Estado de la API, conexión SQL Server y bandera de simulación. |
| `GET` | `/organization` | Pública | Nombre y zona horaria IANA de la organización. |
| `GET` / `PATCH` | `/admin/organization` | JWT (`[AdminOnly]`) | Consulta y actualiza datos de la organización (zona horaria bloqueada tras el primer marcaje). |
| `POST` | `/auth/login` | Pública (rate limited) | Autenticación de administrador; emite JWT HS256 (15 min). |
| `GET` | `/auth/me` | JWT (`[AdminOnly]`) | Identidad del administrador autenticado. |
| `POST` | `/auth/password` | JWT (`[AdminOnly]`) | Cambio de contraseña; incrementa `tokenVersion` e invalida sesiones previas. |
| `GET` / `POST` | `/admin/employees` | JWT (`[AdminOnly]`) | Listado paginado/búsqueda y alta con foto cifrada y código `EMP-` automático. |
| `PATCH` / `DELETE` | `/admin/employees/{id}` | JWT (`[AdminOnly]`) | Edición controlada o desactivación (elimina huella y conserva historial). |
| `POST` | `/admin/employees/{id}/enrollment-ticket` | JWT (`[AdminOnly]`) | Emite ticket JWT de uso único (120 s) para enrolamiento. |
| `GET` | `/admin/attendance` | JWT (`[AdminOnly]`) | Historial paginado con filtros y snapshot de semáforo. |
| `GET` | `/admin/reports/employees` | JWT (`[AdminOnly]`) | Reporte por empleado vía `dbo.usp_Reports_AttendanceSummaryByEmployee`. |
| `GET` | `/admin/reports/daily` | JWT (`[AdminOnly]`) | Tendencia diaria vía `dbo.usp_Reports_DailyPunctualityTrend`. |
| `POST` | `/attendance/mark` | Firma `HMAC-SHA256` | Registro idempotente de asistencia vía `dbo.usp_Attendance_RegisterMark`. |
| `GET` / `POST` | `/device/*` | `X-Device-Token` (`[DeviceOnly]`) | Plantillas y enrolamiento exclusivos del puente (rechaza cabecera `Origin`). |

## Seguridad y confiabilidad

- **Mínimos privilegios en SQL Server:** la API se conecta con la cuenta limitada `presencia_app` (`SELECT, INSERT, UPDATE, DELETE, EXECUTE`), separada de `sa` (usado únicamente por el inicializador `db-init`).
- **Privacidad biométrica:** nunca se almacenan imágenes dactilares; las plantillas y fotografías personales se cifran con `AES-256-GCM` y limpieza de memoria (`ZeroMemory`).
- **Control de concurrencia:** transacciones `SERIALIZABLE`, secuencia SQL atómica para códigos `EMP-` y trigger inmutable que protege el código incluso fuera de la API.
- **Protección perimetral:** validación estricta de DTOs (`JsonUnmappedMemberHandling.Disallow`), cabeceras de seguridad, CORS exacto, Rate Limiting nativo (`120/min` global, `5/min` en login) y manejo global de excepciones sin exponer trazas ni secretos.
- **Cero secretos en el repositorio:** `.env` privado con ACL restringida, excluido de Git y del contexto Docker.

## Instalación y arranque con Docker

### Primera vez desde un clon limpio

```powershell
git clone https://github.com/mchiroyl/presencia-biometric-attendance.git
Set-Location .\presencia-biometric-attendance
npm ci
npm run setup
```

### Arranque sin lector físico (modo estándar Docker)

Mantenga Docker Desktop abierto y ejecute en PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File '.\scripts\start-docker.ps1'
```

- **Interfaz web:** [http://localhost:5173](http://localhost:5173)
- **Swagger UI (API Docs):** [http://localhost:3000/swagger](http://localhost:3000/swagger)
- **Health check:** [http://localhost:3000/health](http://localhost:3000/health)

> **Nota sobre puerto `1433`:** si ya tiene un servicio local de SQL Server en Windows ocupando el puerto `1433`, defina `$env:SQL_HOST_PORT = '1434'` antes de ejecutar el script. Para desactivar Swagger en producción use `ENABLE_SWAGGER=false`.
>
> **Lector físico U.are.U 4500:** agregue `-Usb` (`.\scripts\start-docker.ps1 -Usb`) siguiendo [docs/HARDWARE.md](docs/HARDWARE.md). Sin `-Usb` la simulación permanece deshabilitada (`ALLOW_SIMULATION=false`).
>
> **Importante:** no ejecute `docker compose down -v` si desea conservar el volumen de datos `school-sql-data`.

## Comandos de desarrollo y pruebas

| Comando | Acción |
|---|---|
| `npm run build` | Compila toda la solución `.NET 8` y el frontend `Vite`. |
| `npm test` | Ejecuta pruebas unitarias `.NET 8` (`xUnit`) y frontend (`Vitest`). |
| `npm run db:init` | Crea la BD, aplica migraciones EF Core, Stored Procedures y permisos mínimos. |
| `npm run test:integration` | Pruebas de integración `ASP.NET Core 8` + SQL Server 2022 + Stored Procedures. |
| `node scripts/check-docker.cjs` | Verificación de solo lectura del stack Docker (salud, login, preservación y secretos). |
| `.\scripts\test-local.ps1 -SkipInstall` | Ejecuta la batería local completa incluyendo **Playwright E2E** con puente C# en modo `--simulate`. |

## Interfaz web y Reportes

- **Diseño accesible y consistente:** escala tipográfica legible, contraste WCAG AA, controles de formulario unificados, cifras tabulares (`tabular-nums`) en reloj/KPIs/códigos y diseño responsivo móvil/escritorio.
- **Pestaña Reportes:** KPIs de puntualidad, filtros rápidos (`7 días`, `30 días`, `Mes actual`), tabla consolidada por empleado, barra visual de distribución diaria y exportación CSV segura con semáforo y minutos de desviación.

## Documentación adicional

- [Manual técnico](docs/MANUAL_TECNICO.md) — DI, middlewares, códigos SQL, criptografía, Docker y licencias.
- [Manual de usuario](docs/MANUAL_USUARIO.md) — operación diaria, horarios/semáforo, asistencia y reportes.
- [Preparación y diagnóstico de hardware](docs/HARDWARE.md) — U.are.U 4500, WSL2/`usbipd-win`, Linux nativo y errores USB.
- [Pruebas](docs/PRUEBAS.md) — resultados de las 66 pruebas automatizadas, casos SQL/SP y protocolo físico pendiente.

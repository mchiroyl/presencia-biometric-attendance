# Control de asistencia biométrico escolar — Presencia

[![CI](https://github.com/mchiroyl/presencia-biometric-attendance/actions/workflows/ci.yml/badge.svg)](https://github.com/mchiroyl/presencia-biometric-attendance/actions/workflows/ci.yml)

Sistema de control de asistencia biométrico con **backend en ASP.NET Core 8**, **Clean Architecture**, **Entity Framework Core 8**, **Inyección de Dependencias nativa**, **Stored Procedures en SQL Server 2022**, **Middlewares globales**, **Swagger/OpenAPI** y frontend **React + Vite**.

## Arquitectura

```text
React / Nginx (:5173)  ──JWT Bearer──►  ASP.NET Core 8 Web API (:3000)  ──EF Core 8 + SPs──►  SQL Server Express 2022 (:1433)
React (:5173)          ──WebSocket──►   Puente Biométrico C# / Python (:8080) ──X-Device-Token + HMAC──►  ASP.NET Core 8 API
```

### Solución .NET 8 (`backend/SchoolAttendance.sln`)
- `SchoolAttendance.Domain`: Entidades, excepciones tipadas, interfaces de repositorio y políticas puras (`SchedulePolicy`, `AttendancePolicy`, `TemplateFormatValidator`).
- `SchoolAttendance.Application`: Casos de uso/servicios (`AuthService`, `AdminService`, `AttendanceService`, `BiometricService`, `ReportService`), DTOs, validadores **FluentValidation** y registro DI (`AddApplication`).
- `SchoolAttendance.Infrastructure`: `SchoolAttendanceDbContext` (EF Core 8), migraciones idempotentes, **3 Stored Procedures** en SQL Server, criptografía interoperable (`scrypt`, `AES-256-GCM`, `HMAC-SHA256`, `JWT HS256`), normalización segura de fotos (`SkiaSharp`) y `DatabaseInitializer`.
- `SchoolAttendance.Api`: Controladores REST, middlewares (`GlobalExceptionMiddleware`, `SecurityHeadersMiddleware`), filtros de autorización (`[AdminOnly]`, `[DeviceOnly]`), Rate Limiting nativo y **Swagger** en desarrollo (`/swagger`).
- `SchoolAttendance.UnitTests` y `SchoolAttendance.IntegrationTests`: Pruebas automatizadas con **xUnit** y `WebApplicationFactory<Program>`.

### Stored Procedures y Modelo de datos (SQL Server 2022)

Todo el T-SQL vive como **fuente única de verdad** en archivos `.sql` embebidos en EF Core 8 (`backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/`):

- [01_Schema_Tables_Keys_Constraints.sql](backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/01_Schema_Tables_Keys_Constraints.sql): tablas, llaves primarias (`PK`), foráneas (`FK` con `ON DELETE CASCADE` donde aplica), `CHECK`, `UNIQUE`, `SEQUENCE` (`employee_code_sequence`) y `TRIGGER` (`TR_employees_code_immutable`).
- [02_Indexes_Reporting.sql](backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/02_Indexes_Reporting.sql): índice de cobertura `IX_attendance_schoolDate_covering` con `INCLUDE`.
- [03_SP_Attendance_RegisterMark.sql](backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/03_SP_Attendance_RegisterMark.sql): transacción `SERIALIZABLE` con `UPDLOCK, ROWLOCK, HOLDLOCK`, `TRY/CATCH` + `XACT_ABORT ON`, idempotencia por `captureId`, intervalo mínimo y alternancia estricta `IN`/`OUT`.
- [04_SP_Reports_AttendanceSummaryByEmployee.sql](backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/04_SP_Reports_AttendanceSummaryByEmployee.sql): métricas consolidadas de asistencia y puntualidad por empleado en un rango de fechas.
- [05_SP_Reports_DailyPunctualityTrend.sql](backend/src/SchoolAttendance.Infrastructure/Persistence/Sql/05_SP_Reports_DailyPunctualityTrend.sql): tendencia diaria de asistencia, entradas a tiempo, llegadas tarde/muy tarde y salidas anticipadas.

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

    SCHOOL_CONFIG {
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
        date schoolDate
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

## Arranque con Docker (sin lector físico)

Mantenga Docker Desktop abierto y ejecute en PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File '.\scripts\start-docker.ps1'
```

- Interfaz web: [http://localhost:5173](http://localhost:5173)
- API / Health: [http://localhost:3000/health](http://localhost:3000/health)
- Verificación Docker (solo lectura): `node scripts/check-docker.cjs`

Para habilitar el lector físico U.are.U 4500 en WSL2/Docker agregue `-Usb` (`.\scripts\start-docker.ps1 -Usb`). Sin `-Usb` la simulación permanece deshabilitada (`ALLOW_SIMULATION=false`) y las capturas se bloquean de forma segura.

## Desarrollo local y pruebas

```powershell
npm run build             # Compila solución .NET 8 y frontend Vite
npm test                  # Pruebas unitarias .NET 8 (xUnit) + frontend (Vitest)
npm run db:init           # Crea BD, aplica migraciones EF Core, Stored Procedures y permisos mínimos
npm run test:integration  # Pruebas de integración ASP.NET Core 8 + SQL Server real + Stored Procedures
powershell -ExecutionPolicy Bypass -File '.\scripts\test-local.ps1' -SkipInstall   # Incluye Playwright E2E con puente C# en modo --simulate
```

Swagger está disponible en `http://127.0.0.1:3000/swagger` al iniciar localmente con `.\scripts\start-local.ps1`.

> **Importante:** No use `docker compose down -v` si desea conservar la base de datos SQL Server (`school-sql-data`). El archivo `.env` privado contiene las credenciales locales y nunca debe subirse a Git.

## Interfaz web y Reportes

El frontend fue auditado y refinado siguiendo los criterios de **Impeccable** (escala tipográfica legible, contraste WCAG AA, controles `<select>`/`<input type="file">` unificados, `tabular-nums` en métricas y reloj, y responsividad móvil). Incluye la nueva pestaña **Reportes** con KPIs de puntualidad, resumen por empleado, tendencia diaria y exportación CSV (incluyendo semáforo y minutos de desviación).

## Documentación adicional

- [Manual técnico](docs/MANUAL_TECNICO.md)
- [Manual de usuario](docs/MANUAL_USUARIO.md)
- [Preparación y diagnóstico hardware](docs/HARDWARE.md)
- [Docker/Linux](docs/DOCKER_LINUX.md)
- [Pruebas](docs/PRUEBAS.md)

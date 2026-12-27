# Reporte de pruebas — Presencia (.NET 8)

Actualizado el **26 de diciembre de 2026**. Stack vigente: **ASP.NET Core 8 Web API (Clean Architecture)**, **Entity Framework Core 8**, **SQL Server 2022 Express** (con 5 scripts `.sql` embebidos y 3 Stored Procedures), **React 19 + Vite**, **Nginx** y puentes biométricos (**Python/`libfprint`** en Docker y **C#/.NET 8** local con `Fleck`).

> **Nota sobre hardware físico:** las capturas físicas con dedo real, comportamiento LED y reconexión física por puerto USB requieren el lector **U.are.U 4500 (`05ba:000a`)** conectado y autorizado. Las pruebas automatizadas de flujo completo utilizan el puente C# en modo `--simulate` únicamente dentro del entorno de pruebas; producción mantiene `ALLOW_SIMULATION=false`.

## Resumen de resultados automatizados

| Suite / Verificación | Herramienta | Resultado | Qué valida |
|---|---|---|---|
| Compilación solución `.NET 8` (Debug y Release) | `dotnet build` | **0 advertencias, 0 errores** | `Domain`, `Application`, `Infrastructure`, `Api`, `UnitTests`, `IntegrationTests` |
| Unitarias backend `.NET 8` | `xUnit` (`SchoolAttendance.UnitTests`) | **21 / 21 PASSED** | `AES-256-GCM`, `scrypt`, `HMAC-SHA256`, `JWT`, `SchedulePolicy`, `AttendancePolicy`, `TemplateFormatValidator`, `SkiaSharp`, servicios con fakes DI |
| Integración API + SQL Server 2022 | `xUnit` + `WebApplicationFactory` (`SchoolAttendance.IntegrationTests`) | **2 / 2 PASSED** | Ciclo completo (Auth, RBAC, CRUD empleados, trigger inmutable, `DeviceGuard`, 3 Stored Procedures, `school_app` sin `CREATE TABLE`) + `ConfigRaceTests` con bloqueo `TABLOCKX/HOLDLOCK` |
| Puente biométrico C# | `xUnit` (`Bridge.Tests`) | **17 / 17 PASSED** | Token/Origin WebSocket con `Fleck`, disponibilidad, firma `HMAC-SHA256`, lectura segura de `.env` |
| Puente Linux seguridad | `Python unittest` (`bridge-linux/test_security.py`) | **3 / 3 PASSED** | Autorización de handshake y firma interoperable sin hardware |
| Frontend unitarias | `Vitest` (`frontend/`) | **21 / 21 PASSED** | Protocolo, estado de dispositivo, formulario con foto obligatoria, semáforo, navegación admin y pestaña **Reportes** |
| Flujo E2E en navegador | `Playwright` (`tests/e2e/system.spec.js`) | **2 / 2 PASSED (9.9 s)** | Login, alta con foto, edición, enrolamiento C# `--simulate`, marcaje en kiosco, antirrebote 30 s, móvil `390px` sin scroll horizontal, pestaña **Reportes** y rechazo de token WS inválido |
| Verificación Docker sin USB | `node scripts/check-docker.cjs` | **PASSED** | `sqlserver`, `api`, `web` y `biometric` en `Healthy`; `db-init` en `Exited (0)`; **109 empleados preservados**; 7 secretos privados ausentes del navegador; sin `sa`/bootstrap en `api` |
| Integración continua (GitHub Actions) | `.github/workflows/ci.yml` | **PASSED** ✅ | Jobs `Unit tests and build` y `SQL Server integration` en verde (run `52028286847`) |

**Total de pruebas automatizadas:** **66 pruebas aprobadas** (21 backend unit + 2 backend integración SQL E2E + 17 puente C# + 3 puente Python + 21 frontend + 2 Playwright E2E).

## Cómo reproducir

```powershell
npm run build             # Compila solución .NET 8 y frontend Vite
npm test                  # Unitarias .NET 8 (21) + frontend Vitest (21)
npm run db:init           # Migraciones EF Core 8 + 5 scripts .sql embebidos + permisos mínimos
npm run test:integration  # Integración ASP.NET Core 8 + SQL Server 2022 + Stored Procedures
node scripts/check-docker.cjs
powershell -ExecutionPolicy Bypass -File '.\scripts\test-local.ps1' -SkipInstall
```

Si Windows ocupa el puerto `1433` con una instancia local de SQL Server, utilice `$env:SQL_HOST_PORT = '1434'` para Docker y `$env:SQL_PORT = '1434'` para comandos locales contra SQL Server en contenedor.

## Cobertura de integración SQL Server y Stored Procedures

1. `GET /health` con origen externo no recibe `Access-Control-Allow-Origin`.
2. Rutas `/admin/*` sin JWT → `401`; contraseña inválida → `401`.
3. Propiedades desconocidas, `code` suministrado por cliente o alta sin foto → `400`.
4. Alta con foto cifrada (`AES-256-GCM`), normalización (`SkiaSharp` → JPEG sin metadatos) y código `EMP-` generado por secuencia SQL.
5. `GET /admin/employees/{id}/photo` exige JWT y no expone `encryptedPhoto` en listados.
6. Modificación de `code` rechazada por API (`400`) y por trigger `dbo.TR_employees_code_immutable` en SQL directo.
7. Permisos mínimos verificados: `school_app` tiene `CREATE TABLE = 0` y `INSERT = 1` (+ `EXECUTE` en esquema `dbo`).
8. Rutas `/device/*` exigen `X-Device-Token` y rechazan cabecera `Origin` (`401`).
9. Enrolamiento con ticket JWT de uso único (`120 s`), preautorización y rechazo de reutilización (`409`); plantilla persistida cifrada.
10. `dbo.usp_Attendance_RegisterMark`: bloqueo de simulación deshabilitada (`403`), firma inválida/antigua (`401`), `IN` inicial, reintento idempotente por `captureId`, conservación del snapshot de horario, `OUT` alternado, serialización de 2 capturas concurrentes e intervalo mínimo (`409`).
11. `dbo.usp_Reports_AttendanceSummaryByEmployee` y `dbo.usp_Reports_DailyPunctualityTrend`: agregaciones verificadas con datos reales en SQL Server.
12. Cambio de contraseña incrementa `tokenVersion` e invalida el JWT anterior; desactivar administrador invalida la nueva sesión; revocar consentimiento elimina la plantilla biométrica.
13. `ConfigRaceTests`: crea una BD temporal nueva, ejecuta `Database.MigrateAsync()` aplicando los **5 archivos `.sql` embebidos**, reproduce bloqueo `TABLOCKX, HOLDLOCK` y verifica consistencia entre cambio de zona horaria inicial y primer marcaje.

## Protocolo de aceptación física (pendiente con lector conectado)

Cuando se conecte una unidad **U.are.U 4500 (`05ba:000a`)**:

1. Autorizar con `usbipd bind --hardware-id 05ba:000a` y arrancar con `.\scripts\start-docker.ps1 -Usb`.
2. Confirmar `mode=hardware`, `available=true` con `node scripts/check-hardware.cjs` y `test_live.py`.
3. Enrolar un empleado activo con consentimiento firmado; verificar que SQL almacene únicamente plantilla cifrada (sin imágenes).
4. Registrar entrada (`IN`), esperar 30 s, registrar salida (`OUT`) y confirmar rechazo de un dedo no registrado.
5. Verificar desconexión/reconexión física USB y comportamiento LED durante captura.
6. Revocar consentimiento y confirmar eliminación de plantilla y rechazo de nuevos marcajes.

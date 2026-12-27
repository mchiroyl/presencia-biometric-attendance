# Manual técnico — Presencia (.NET 8)

Referencia interna de implementación, seguridad, contenedores y licencias. Para la visión general, stack, diagramas de arquitectura y ER, tabla de endpoints e instalación rápida, consulte [README](../README.md).

## Inyección de Dependencias y pipeline HTTP

- **`AddApplication()`**: registra `IClock` como `Singleton`, validadores **FluentValidation** del ensamblado y los servicios de negocio (`AuthService`, `AdminService`, `AttendanceService`, `BiometricService`, `ReportService`) como `Scoped`.
- **`AddInfrastructure()`**: registra `AppConfiguration`, `RuntimeSettings`, `IPasswordHasher`, `ICryptoService`, `IJwtTokenService` y `IPhotoNormalizer` como `Singleton`; `PresenciaDbContext` y los repositorios (`IHealthRepository`, `IAuthRepository`, `IAdminRepository`, `IAttendanceRepository`, `IBiometricRepository`, `IReportRepository`) como `Scoped`.
- **Middlewares personalizados**:
  - `GlobalExceptionMiddleware`: traduce `AppException`, errores JSON (`400`), `SqlException` `2601`/`2627` (`409`) y excepciones no controladas (`500` sin trazas sensibles) a `{ statusCode, message, traceId }`.
  - `SecurityHeadersMiddleware`: establece `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cross-Origin-Opener-Policy: same-origin`, `Cross-Origin-Resource-Policy: same-site` y `Cache-Control: no-store`.
- **Rate Limiting nativo (`AddRateLimiter`)**: límite global de `120 req/min` y política `"login"` de `5 req/min` (`429 Too Many Requests`). En entorno `Testing` el límite de login se eleva a `60 req/min` para pruebas automatizadas.
- **Filtros de autorización (`ServiceFilterAttribute`)**:
  - `[AdminOnly]` (`AdminAuthFilter`): valida Bearer JWT `HS256` (`ClockSkew = Zero`) y comprueba `active` y `tokenVersion` en SQL Server.
  - `[DeviceOnly]` (`DeviceAuthFilter`): valida `X-Device-Token` en tiempo constante y rechaza cualquier petición con cabecera `Origin`.
- **Swagger / OpenAPI**: habilitado en `Development` y opcionalmente en Docker con `ENABLE_SWAGGER=true` (limitado a loopback `127.0.0.1:3000/swagger`, esquema Bearer JWT).

## EF Core 8, migraciones y errores de negocio T-SQL

- **Trigger y `OUTPUT` en SQL Server**: `Employee` se mapea con `tb.HasTrigger("TR_employees_code_immutable")` en `PresenciaDbContext` para evitar conflictos con la cláusula `OUTPUT` de EF Core 8.
- **Lecturas sin tracking**: los listados, resúmenes y consultas administrativas usan `.AsNoTracking()` con proyecciones explícitas que nunca incluyen `passwordHash`, `encryptedPhoto` ni `encryptedFmd`.
- **Ejecución de scripts embebidos**: las migraciones (`20261226000001_BaselineSchema`, `20261226000002_AddReportingStoredProceduresAndIndexes` y `20261226000003_RenameToEnterpriseDomain`) cargan los archivos de `Persistence/Sql/` mediante `SqlScriptLoader` y se aplican con `Database.MigrateAsync()` (`--init-db`).
- **Compatibilidad de nombres en `.env`**: instalaciones nuevas usan `PresenciaAttendance`/`presencia_app`/`APP_TIMEZONE`; el inicializador acepta además el par legacy existente para migraciones sin pérdida de datos.
- **Mapeo de errores de `dbo.usp_Attendance_RegisterMark`**:
  - `51010` — Empleado inactivo o consentimiento revocado → `403 Forbidden`.
  - `51011` — No existe huella registrada para este modo → `403 Forbidden`.
  - `51012` — `captureId` reutilizado para otra identidad/dispositivo → `409 Conflict`.
  - `51013` — Intervalo mínimo entre marcajes no cumplido → `409 Conflict`.
- **Flags del binario `Presencia.Api.dll`**:
  - `--init-db`: crea BD y login de mínimos privilegios (`presencia_app`, si faltan), aplica migraciones, otorga `SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::dbo` y siembra `organization_config` / admin inicial.
  - `--healthcheck`: consulta `http://127.0.0.1:3000/health` para el healthcheck nativo de Docker sin instalar `curl` ni `node`.

## Parámetros criptográficos y procesamiento de imágenes

- **Contraseñas (`ScryptPasswordHasher`)**: `scrypt$<saltHex32>$<hashHex128>` vía `BouncyCastle.Cryptography` (`N=16384`, `r=8`, `p=1`, `dkLen=64`) con comparación `CryptographicOperations.FixedTimeEquals`.
- **Fotos y plantillas (`AesGcmCryptoService`)**: `AES-256-GCM` nativo (`System.Security.Cryptography.AesGcm`) en formato `<base64(iv12)>.<base64(tag16)>.<base64(ciphertext)>` con `ZeroMemory` al liberar buffers sensibles.
- **Evidencia biométrica**: `HMAC-SHA256` hexadecimal en minúsculas sobre `deviceId\nemployeeId\ncaptureId\ncapturedAt\nmode`, con ventana válida `-5s..+60s`.
- **JWT (`JwtTokenService`)**: `HS256`; tokens administrativos con duración de `15 min` y tickets de enrolamiento (`aud: device-enrollment`) de un solo uso con duración de `120 s` (almacenados en BD únicamente como hash SHA-256).
- **Imágenes (`SkiaPhotoNormalizer`)**: `SkiaSharp` (con `SkiaSharp.NativeAssets.Linux.NoDependencies`, MIT) valida JPEG/PNG ≤ 2 MB, ≤ 20 M px y 1 frame; aplica orientación EXIF, redimensiona a máximo `800×1000`, recodifica desde píxeles a JPEG calidad `82` (eliminando EXIF/GPS/IPTC/XMP).

## Diseño de contenedores Docker y motor `libfprint`

- **`docker/api.Dockerfile`**: build multi-stage `mcr.microsoft.com/dotnet/sdk:8.0` → `mcr.microsoft.com/dotnet/aspnet:8.0` ejecutando como usuario no-root `app`, sin secretos en la imagen.
- **`docker/node.Dockerfile`**: compila únicamente `frontend/` y lo sirve con `nginxinc/nginx-unprivileged:stable-alpine`.
- **`biometric` (`bridge-linux/Dockerfile`)**: único contenedor con acceso al bus USB (solo en arranque `-Usb`); ejecuta como UID/GID `10001`, `read_only: true`, `tmpfs` en `/tmp`, `cap_drop: [ALL]`, `no-new-privileges:true`, sin `privileged` ni montaje del socket Docker.
- **Comparador biométrico Linux**: `libfprint 1.94.5` (driver `uru4000`) compilado con extensión NBIS umbral `40`. Compara cada lectura contra todas las plantillas compatibles; coincidencias múltiples o huella duplicada se rechazan. `FpPrint.serialize()` descarta la imagen dactilar.
- **Compatibilidad de formatos**: `LIBFPRINT-v1` (puente Linux) y `ANSI-FMD-XML` (puente C# con SDK HID) no son intercambiables; migrar entre motores requiere reenrolamiento.
- **Licencias y límites operativos**: `libfprint` se distribuye bajo **LGPL-2.1-or-later** (código fuente y licencia incluidos en `/usr/share/school-libfprint/` dentro de la imagen); no se requiere comprar SDK HID. Aplican los términos propios de SQL Server Express (límites de tamaño/recursos) y Docker Desktop.
- **Cambiar a ejecución local fuera de Docker (`start-local.ps1`)**:
  ```powershell
  docker compose -f docker-compose.yml -f docker-compose.linux.yml -f docker-compose.desktop.yml stop api web biometric
  powershell -ExecutionPolicy Bypass -File scripts/start-local.ps1
  ```
  *(Conserva SQL Server y su volumen `school-sql-data`.)*

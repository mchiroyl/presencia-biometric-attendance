using System.Text.RegularExpressions;
using Presencia.Application.Ports;
using TimeZoneConverter;

namespace Presencia.Infrastructure.Configuration;

public sealed partial class AppConfiguration
{
    public string SqlHost { get; init; } = "127.0.0.1";
    public int SqlPort { get; init; } = 1433;
    public string SqlDatabase { get; init; } = "PresenciaAttendance";
    public string SqlUsername { get; init; } = "presencia_app";
    public string SqlPassword { get; init; } = string.Empty;
    public string JwtSecret { get; init; } = string.Empty;
    public string DeviceToken { get; init; } = string.Empty;
    public string DeviceSigningKey { get; init; } = string.Empty;
    public string BiometricEncryptionKey { get; init; } = string.Empty;
    public string DeviceId { get; init; } = "local-reader-01";
    public string[] AllowedOrigins { get; init; } = [];
    public string AppTimeZone { get; init; } = "America/Guatemala";
    public int MinMarkIntervalSeconds { get; init; } = 30;
    public bool AllowSimulation { get; init; }
    public int Port { get; init; } = 3000;

    public string BuildConnectionString(string? usernameOverride = null, string? passwordOverride = null, string? databaseOverride = null)
    {
        var user = usernameOverride ?? SqlUsername;
        var pass = passwordOverride ?? SqlPassword;
        var db = databaseOverride ?? SqlDatabase;
        return $"Server={SqlHost},{SqlPort};Database={db};User Id={user};Password={pass};Encrypt=True;TrustServerCertificate=True;MultipleActiveResultSets=False;";
    }

    public RuntimeSettings ToRuntimeSettings() => new()
    {
        DeviceId = DeviceId,
        MinMarkIntervalSeconds = MinMarkIntervalSeconds,
        AllowSimulation = AllowSimulation,
        DefaultTimeZone = AppTimeZone,
        DeviceToken = DeviceToken,
        AllowedOrigins = AllowedOrigins
    };

    private static readonly string[] AllowedRuntimeKeys =
    [
        "PORT", "SQL_HOST", "SQL_PORT", "SQL_DATABASE", "SQL_USERNAME", "SQL_PASSWORD",
        "JWT_SECRET", "DEVICE_TOKEN", "DEVICE_SIGNING_KEY", "BIOMETRIC_ENCRYPTION_KEY",
        "DEVICE_ID", "ALLOWED_ORIGINS", "APP_TIMEZONE", "SCHOOL_TIMEZONE", "MIN_MARK_INTERVAL_SECONDS", "ALLOW_SIMULATION"
    ];

    public static string? FindRootEnvFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        var cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), ".env");
        return File.Exists(cwdCandidate) ? cwdCandidate : null;
    }

    public static Dictionary<string, string> ParseDotEnvFile(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in File.ReadAllLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var sep = line.IndexOf('=');
            if (sep <= 0) continue;
            var key = line[..sep].Trim();
            var value = line[(sep + 1)..].Trim();
            if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }
            result[key] = value;
        }
        return result;
    }

    public static AppConfiguration LoadRuntime()
    {
        // Runtime usa solo su configuración: no importa credenciales sa ni bootstrap al entorno.
        var fileValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var envFile = FindRootEnvFile();
        if (envFile is not null)
        {
            var parsed = ParseDotEnvFile(envFile);
            foreach (var key in AllowedRuntimeKeys)
            {
                if (parsed.TryGetValue(key, out var val))
                {
                    fileValues[key] = val;
                }
            }
        }

        string Get(string key, string? fallback = null)
        {
            var envVal = Environment.GetEnvironmentVariable(key);
            if (envVal is not null) return envVal;
            if (fileValues.TryGetValue(key, out var fileVal)) return fileVal;
            return fallback ?? string.Empty;
        }

        string Required(string key)
        {
            var value = Get(key);
            if (string.IsNullOrEmpty(value) || value.StartsWith("GENERAR", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Falta configurar {key}");
            }
            return value;
        }

        string Hex32(string key)
        {
            var value = Required(key);
            if (!Hex64Regex().IsMatch(value))
            {
                throw new InvalidOperationException($"{key} debe ser 32 bytes hex");
            }
            return value;
        }

        int IntRange(string key, int fallback, int min, int max)
        {
            var raw = Get(key);
            if (string.IsNullOrEmpty(raw)) return fallback;
            if (!int.TryParse(raw, out var value) || value < min || value > max)
            {
                throw new InvalidOperationException($"Valor inválido: {key}");
            }
            return value;
        }

        var containerized = string.Equals(Environment.GetEnvironmentVariable("CONTAINERIZED"), "true", StringComparison.OrdinalIgnoreCase);
        var sqlHost = Required("SQL_HOST");
        if (sqlHost is not ("127.0.0.1" or "localhost") && !(containerized && sqlHost == "sqlserver"))
        {
            throw new InvalidOperationException("SQL debe estar en loopback o en el servicio privado sqlserver de Docker");
        }

        var origins = Required("ALLOWED_ORIGINS")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (origins.Length == 0 || origins.Any(o => !LocalOriginRegex().IsMatch(o)))
        {
            throw new InvalidOperationException("Origen local inválido");
        }

        var timeZone = Get("APP_TIMEZONE");
        if (string.IsNullOrEmpty(timeZone)) timeZone = Get("SCHOOL_TIMEZONE", "America/Guatemala");
        if (!TZConvert.TryGetTimeZoneInfo(timeZone, out _))
        {
            throw new InvalidOperationException($"Zona horaria IANA inválida: {timeZone}");
        }

        return new AppConfiguration
        {
            Port = IntRange("PORT", 3000, 1, 65535),
            SqlHost = sqlHost,
            SqlPort = IntRange("SQL_PORT", 1433, 1, 65535),
            SqlDatabase = Required("SQL_DATABASE"),
            SqlUsername = Required("SQL_USERNAME"),
            SqlPassword = Required("SQL_PASSWORD"),
            JwtSecret = Hex32("JWT_SECRET"),
            DeviceToken = Hex32("DEVICE_TOKEN"),
            DeviceSigningKey = Hex32("DEVICE_SIGNING_KEY"),
            BiometricEncryptionKey = Hex32("BIOMETRIC_ENCRYPTION_KEY"),
            DeviceId = Required("DEVICE_ID"),
            AllowedOrigins = origins,
            AppTimeZone = timeZone,
            MinMarkIntervalSeconds = IntRange("MIN_MARK_INTERVAL_SECONDS", 30, 0, 3600),
            AllowSimulation = string.Equals(Get("ALLOW_SIMULATION"), "true", StringComparison.OrdinalIgnoreCase)
        };
    }

    [GeneratedRegex(@"^[a-fA-F0-9]{64}$")]
    private static partial Regex Hex64Regex();

    [GeneratedRegex(@"^http://(localhost|127\.0\.0\.1):5173$")]
    private static partial Regex LocalOriginRegex();
}

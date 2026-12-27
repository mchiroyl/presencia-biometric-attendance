using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Presencia.Domain.Entities;
using Presencia.Infrastructure.Configuration;
using Presencia.Infrastructure.Security;

namespace Presencia.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    private static readonly (string Db, string User)[] AllowedTargets =
    [
        ("PresenciaAttendance", "presencia_app"),
        ("SchoolAttendance", "school_app")
    ];

    public static async Task InitializeAsync(CancellationToken ct = default)
    {
        var fileValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var envFile = AppConfiguration.FindRootEnvFile();
        if (envFile is not null)
        {
            fileValues = AppConfiguration.ParseDotEnvFile(envFile);
        }

        string Get(string key, string? fallback = null)
        {
            var envVal = Environment.GetEnvironmentVariable(key);
            if (envVal is not null) return envVal;
            if (fileValues.TryGetValue(key, out var fileVal)) return fileVal;
            return fallback ?? string.Empty;
        }

        var saPassword = Get("SQL_SA_PASSWORD");
        if (string.IsNullOrEmpty(saPassword))
        {
            throw new InvalidOperationException("Falta SQL_SA_PASSWORD en .env raíz o entorno");
        }

        var dbName = Get("SQL_DATABASE");
        var appUser = Get("SQL_USERNAME");
        var appPassword = Get("SQL_PASSWORD");
        var host = Get("SQL_HOST", "127.0.0.1");
        var port = int.Parse(Get("SQL_PORT", "1433"));
        var timeZone = Get("APP_TIMEZONE");
        if (string.IsNullOrEmpty(timeZone)) timeZone = Get("SCHOOL_TIMEZONE", "America/Guatemala");
        var bootstrapEmail = Get("BOOTSTRAP_ADMIN_EMAIL").Trim().ToLowerInvariant();
        var bootstrapPassword = Get("BOOTSTRAP_ADMIN_PASSWORD");

        var matched = AllowedTargets.FirstOrDefault(t => t.Db == dbName && t.User == appUser);
        if (matched.Db is null)
        {
            throw new InvalidOperationException("Inicializador limitado a PresenciaAttendance/presencia_app (o legacy SchoolAttendance/school_app).");
        }

        if (string.IsNullOrEmpty(appPassword))
        {
            throw new InvalidOperationException("Falta SQL_PASSWORD");
        }

        // Identificadores tomados exclusivamente de la lista permitida (nunca de entrada de usuario).
        var safeDb = matched.Db;
        var safeUser = matched.User;
        var escapedAppPass = "N'" + appPassword.Replace("'", "''") + "'";

        var masterConn = $"Server={host},{port};Database=master;User Id=sa;Password={saPassword};Encrypt=True;TrustServerCertificate=True;";
        await using (var conn = new SqlConnection(masterConn))
        {
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID('{safeDb}') IS NULL CREATE DATABASE [{safeDb}];
                IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = '{safeUser}')
                    CREATE LOGIN [{safeUser}] WITH PASSWORD = {escapedAppPass}, CHECK_POLICY = ON;
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var targetConn = $"Server={host},{port};Database={safeDb};User Id=sa;Password={saPassword};Encrypt=True;TrustServerCertificate=True;";
        var options = new DbContextOptionsBuilder<PresenciaDbContext>()
            .UseSqlServer(targetConn)
            .Options;

        await using var db = new PresenciaDbContext(options);
        await db.Database.MigrateAsync(ct);

        var grantSql = safeUser == "presencia_app"
            ? """
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'presencia_app')
                    CREATE USER [presencia_app] FOR LOGIN [presencia_app];
                GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::dbo TO [presencia_app];
              """
            : """
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'school_app')
                    CREATE USER [school_app] FOR LOGIN [school_app];
                GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::dbo TO [school_app];
              """;
        await db.Database.ExecuteSqlRawAsync(grantSql, ct);

        if (!string.IsNullOrEmpty(bootstrapEmail))
        {
            var exists = await db.AdminUsers.AnyAsync(a => a.Email == bootstrapEmail, ct);
            if (!exists)
            {
                if (bootstrapPassword.Length < 12)
                {
                    throw new InvalidOperationException("Se necesita contraseña inicial de 12 caracteres");
                }

                var hasher = new ScryptPasswordHasher();
                db.AdminUsers.Add(new AdminUser
                {
                    Id = Guid.NewGuid(),
                    Email = bootstrapEmail,
                    PasswordHash = hasher.Hash(bootstrapPassword),
                    Active = true,
                    TokenVersion = 0
                });
                await db.SaveChangesAsync(ct);
            }
        }

        if (!await db.OrganizationConfigs.AnyAsync(s => s.Id == 1, ct))
        {
            db.OrganizationConfigs.Add(new OrganizationConfig { Id = 1, Name = "Mi Organización", TimeZone = timeZone });
            await db.SaveChangesAsync(ct);
        }

        Console.WriteLine("Base, migraciones EF Core, Stored Procedures, cuenta limitada y administrador inicial preparados.");
    }
}

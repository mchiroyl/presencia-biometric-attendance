using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SchoolAttendance.Domain.Entities;
using SchoolAttendance.Infrastructure.Configuration;
using SchoolAttendance.Infrastructure.Security;

namespace SchoolAttendance.Infrastructure.Persistence;

public static class DatabaseInitializer
{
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
        var timeZone = Get("SCHOOL_TIMEZONE", "America/Guatemala");
        var bootstrapEmail = Get("BOOTSTRAP_ADMIN_EMAIL").Trim().ToLowerInvariant();
        var bootstrapPassword = Get("BOOTSTRAP_ADMIN_PASSWORD");

        if (dbName != "SchoolAttendance" || appUser != "school_app")
        {
            throw new InvalidOperationException("Inicializador limitado a SchoolAttendance/school_app");
        }

        if (string.IsNullOrEmpty(appPassword))
        {
            throw new InvalidOperationException("Falta SQL_PASSWORD");
        }

        var masterConn = $"Server={host},{port};Database=master;User Id=sa;Password={saPassword};Encrypt=True;TrustServerCertificate=True;";
        await using (var conn = new SqlConnection(masterConn))
        {
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            var escapedAppPass = "N'" + appPassword.Replace("'", "''") + "'";
            cmd.CommandText = $"""
                IF DB_ID('SchoolAttendance') IS NULL CREATE DATABASE SchoolAttendance;
                IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'school_app')
                    CREATE LOGIN school_app WITH PASSWORD = {escapedAppPass}, CHECK_POLICY = ON;
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var targetConn = $"Server={host},{port};Database={dbName};User Id=sa;Password={saPassword};Encrypt=True;TrustServerCertificate=True;";
        var options = new DbContextOptionsBuilder<SchoolAttendanceDbContext>()
            .UseSqlServer(targetConn)
            .Options;

        await using var db = new SchoolAttendanceDbContext(options);
        await db.Database.MigrateAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'school_app')
                CREATE USER school_app FOR LOGIN school_app;
            GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::dbo TO school_app;
            """, ct);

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

        if (!await db.SchoolConfigs.AnyAsync(s => s.Id == 1, ct))
        {
            db.SchoolConfigs.Add(new SchoolConfig { Id = 1, Name = "Centro Educativo", TimeZone = timeZone });
            await db.SaveChangesAsync(ct);
        }

        Console.WriteLine("Base, migraciones EF Core, Stored Procedures, cuenta limitada y administrador inicial preparados.");
    }
}

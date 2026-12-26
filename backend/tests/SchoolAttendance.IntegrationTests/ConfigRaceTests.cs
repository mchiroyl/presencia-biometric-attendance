using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SchoolAttendance.Domain.Entities;
using SchoolAttendance.Domain.Policies;
using SchoolAttendance.Infrastructure.Configuration;
using SchoolAttendance.Infrastructure.Persistence;
using SchoolAttendance.Infrastructure.Persistence.Repositories;
using SchoolAttendance.Infrastructure.Security;
using Xunit;

namespace SchoolAttendance.IntegrationTests;

public sealed class ConfigRaceTests
{
    [Fact]
    public async Task UpdateSchoolAndFirstAttendanceMark_CoordinateTimeZoneWithoutReinterpretingHistory()
    {
        var envPath = AppConfiguration.FindRootEnvFile() ?? throw new InvalidOperationException("Falta .env raíz");
        var env = AppConfiguration.ParseDotEnvFile(envPath);
        var host = Environment.GetEnvironmentVariable("SQL_HOST") ?? env.GetValueOrDefault("SQL_HOST", "127.0.0.1");
        var port = Environment.GetEnvironmentVariable("SQL_PORT") ?? env.GetValueOrDefault("SQL_PORT", "1433");
        var saPassword = Environment.GetEnvironmentVariable("SQL_SA_PASSWORD") ?? env["SQL_SA_PASSWORD"];
        var encryptionKey = env["BIOMETRIC_ENCRYPTION_KEY"];
        var signingKey = env["DEVICE_SIGNING_KEY"];

        var tempDbName = $"SchoolAttendanceRace_{Guid.NewGuid():N}";
        var masterConn = $"Server={host},{port};Database=master;User Id=sa;Password={saPassword};Encrypt=True;TrustServerCertificate=True;";
        var tempConn = $"Server={host},{port};Database={tempDbName};User Id=sa;Password={saPassword};Encrypt=True;TrustServerCertificate=True;";

        await using (var master = new SqlConnection(masterConn))
        {
            await master.OpenAsync();
            await using var cmd = master.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE [{tempDbName}]";
            await cmd.ExecuteNonQueryAsync();
        }

        try
        {
            var opts = new DbContextOptionsBuilder<SchoolAttendanceDbContext>().UseSqlServer(tempConn).Options;
            Guid employeeId;

            await using (var setupDb = new SchoolAttendanceDbContext(opts))
            {
                await setupDb.Database.MigrateAsync();
                var crypto = new AesGcmCryptoService(encryptionKey, signingKey);
                var now = DateTime.UtcNow;

                setupDb.SchoolConfigs.Add(new SchoolConfig { Id = 1, Name = "Race", TimeZone = "America/Guatemala" });
                employeeId = Guid.NewGuid();
                setupDb.Employees.Add(new Employee
                {
                    Id = employeeId,
                    CreatedAt = now,
                    Code = "RACE-1",
                    FullName = "Prueba concurrente",
                    Active = true,
                    ConsentSignature = "Prueba concurrente",
                    ConsentSignedAt = now,
                    ConsentVersion = "1.0",
                    HasPhoto = false
                });
                setupDb.Biometrics.Add(new Biometric
                {
                    Id = Guid.NewGuid(),
                    CreatedAt = now,
                    EmployeeId = employeeId,
                    EncryptedFmd = crypto.Encrypt("SIMULATED-FMD:race"),
                    Format = "SIMULATION-v1",
                    Mode = "simulation"
                });
                await setupDb.SaveChangesAsync();
            }

            var targetZone = AttendancePolicy.GetSchoolDate(DateTime.UtcNow, "Pacific/Kiritimati") !=
                             AttendancePolicy.GetSchoolDate(DateTime.UtcNow, "America/Guatemala")
                ? "Pacific/Kiritimati"
                : "Etc/GMT+12";

            // Un lock real de tabla detiene el chequeo previo. La captura debe esperar la
            // misma configuración, no tomar una zona vieja antes de insertar.
            await using var gateConn = new SqlConnection(tempConn);
            await gateConn.OpenAsync();
            await using var gateTx = gateConn.BeginTransaction(IsolationLevel.Serializable);
            await using (var lockCmd = gateConn.CreateCommand())
            {
                lockCmd.Transaction = gateTx;
                lockCmd.CommandText = "SELECT COUNT(*) FROM dbo.attendance WITH (TABLOCKX, HOLDLOCK)";
                _ = await lockCmd.ExecuteScalarAsync();
            }

            var updateTask = Task.Run(async () =>
            {
                await using var db = new SchoolAttendanceDbContext(opts);
                return await new AdminRepository(db).UpdateSchoolAsync("Race", targetZone);
            });

            await Task.Delay(200);

            var markTask = Task.Run(async () =>
            {
                await using var db = new SchoolAttendanceDbContext(opts);
                return await new AttendanceRepository(db).RegisterMarkAsync(
                    employeeId, Guid.NewGuid(), "local-reader-01", DateTime.UtcNow, "simulation", 0, DateTime.UtcNow);
            });

            await Task.Delay(200);
            await gateTx.CommitAsync();

            await Task.WhenAll(updateTask, markTask);
            var attendance = await markTask;

            await using var verifyDb = new SchoolAttendanceDbContext(opts);
            var config = await verifyDb.SchoolConfigs.AsNoTracking().FirstAsync(s => s.Id == 1);
            Assert.Equal(targetZone, config.TimeZone);
            Assert.Equal(AttendancePolicy.GetSchoolDate(attendance.CreatedAt, config.TimeZone), attendance.SchoolDate);
        }
        finally
        {
            await using var master = new SqlConnection(masterConn);
            await master.OpenAsync();
            await using var drop = master.CreateCommand();
            drop.CommandText = $"IF DB_ID('{tempDbName}') IS NOT NULL BEGIN ALTER DATABASE [{tempDbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{tempDbName}]; END";
            await drop.ExecuteNonQueryAsync();
        }
    }
}

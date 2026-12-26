using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Infrastructure.Configuration;
using SchoolAttendance.Infrastructure.Persistence;
using SkiaSharp;
using Xunit;

namespace SchoolAttendance.IntegrationTests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public ApiFactory()
    {
        // Program.cs lee AppConfiguration.LoadRuntime() antes de ejecutar ConfigureWebHost.
        Environment.SetEnvironmentVariable("ALLOW_SIMULATION", "true");
        Environment.SetEnvironmentVariable("MIN_MARK_INTERVAL_SECONDS", "0");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
    }
}

public sealed class ApiAndStoredProcedureTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;
    private readonly Dictionary<string, string> _env;
    private readonly string _testPhoto;

    public ApiAndStoredProcedureTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        var envPath = AppConfiguration.FindRootEnvFile() ?? throw new InvalidOperationException("Falta .env raíz");
        _env = AppConfiguration.ParseDotEnvFile(envPath);

        using var img = new SKBitmap(64, 80);
        img.Erase(new SKColor(170, 170, 170));
        using var skImg = SKImage.FromBitmap(img);
        using var png = skImg.Encode(SKEncodedImageFormat.Png, 100);
        _testPhoto = $"data:image/png;base64,{Convert.ToBase64String(png.ToArray())}";
    }

    private async Task<string> LoginAsync(string? email = null, string? password = null)
    {
        var resp = await _client.PostAsJsonAsync("/auth/login", new
        {
            email = email ?? _env["BOOTSTRAP_ADMIN_EMAIL"],
            password = password ?? _env["BOOTSTRAP_ADMIN_PASSWORD"]
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private object SignedMark(Guid employeeId, Guid? captureId = null, DateTimeOffset? capturedAt = null, string mode = "simulation")
    {
        var deviceId = _env["DEVICE_ID"];
        var capId = captureId ?? Guid.NewGuid();
        var ts = (capturedAt ?? DateTimeOffset.UtcNow).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
        var payload = string.Join('\n', deviceId, employeeId.ToString(), capId.ToString(), ts, mode);
        var sig = Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(_env["DEVICE_SIGNING_KEY"]), Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        return new { deviceId, employeeId, captureId = capId, capturedAt = ts, mode, signature = sig };
    }

    [Fact]
    public async Task FullLifecycle_Auth_Employees_Enrollment_StoredProcedures_And_Reports()
    {
        var marker = Guid.NewGuid().ToString("N")[..8];

        // Health & CORS exacto
        var healthReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        healthReq.Headers.Add("Origin", "https://evil.example");
        var healthResp = await _client.SendAsync(healthReq);
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
        Assert.False(healthResp.Headers.Contains("Access-Control-Allow-Origin"));

        // Protege administración sin JWT y rechaza contraseña incorrecta
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/admin/employees")).StatusCode);
        var badLogin = await _client.PostAsJsonAsync("/auth/login", new { email = _env["BOOTSTRAP_ADMIN_EMAIL"], password = "incorrect-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);

        var token = await LoginAsync();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Rechaza campos no permitidos y código suministrado por cliente
        var badCreate = await _client.PostAsJsonAsync("/admin/employees", new { code = marker, fullName = "Prueba", unknown = true });
        Assert.Equal(HttpStatusCode.BadRequest, badCreate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/admin/employees", new { fullName = "Sin foto" })).StatusCode);

        // Crea empleado con foto cifrada y consentimiento
        var createResp = await _client.PostAsJsonAsync("/admin/employees", new
        {
            photoDataUrl = _testPhoto,
            fullName = $"Empleado Net8 {marker}",
            position = "Docente",
            scheduledExit = "12:45",
            consentSignature = $"Empleado Net8 {marker}"
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        using var createdDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
        var employeeId = createdDoc.RootElement.GetProperty("id").GetGuid();
        var employeeCode = createdDoc.RootElement.GetProperty("code").GetString()!;
        Assert.Matches(@"^EMP-\d{6,}$", employeeCode);
        Assert.False(createdDoc.RootElement.TryGetProperty("encryptedPhoto", out _));
        Assert.False(createdDoc.RootElement.GetProperty("hasBiometric").GetBoolean());

        try
        {
            // Foto protegida sin JWT
            var anonClient = _factory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync($"/admin/employees/{employeeId}/photo")).StatusCode);
            var photoResp = await _client.GetAsync($"/admin/employees/{employeeId}/photo");
            Assert.Equal(HttpStatusCode.OK, photoResp.StatusCode);
            using var photoDoc = JsonDocument.Parse(await photoResp.Content.ReadAsStringAsync());
            Assert.StartsWith("data:image/jpeg;base64,", photoDoc.RootElement.GetProperty("photoDataUrl").GetString());

            // Inmutabilidad de código en API y en trigger SQL
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PatchAsJsonAsync($"/admin/employees/{employeeId}", new { code = "CHANGED" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PatchAsJsonAsync($"/admin/employees/{employeeId}", new { fullName = (string?)null })).StatusCode);
            var updateResp = await _client.PatchAsJsonAsync($"/admin/employees/{employeeId}", new { position = "Dirección" });
            Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SchoolAttendanceDbContext>();
                await Assert.ThrowsAnyAsync<SqlException>(() =>
                    db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.employees SET code = {"CHANGED-SQL"} WHERE id = {employeeId}"));

                var conn = db.Database.GetDbConnection();
                await conn.OpenAsync();
                try
                {
                    await using var permCmd = conn.CreateCommand();
                    permCmd.CommandText = "SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE') AS ddl, HAS_PERMS_BY_NAME('dbo.employees','OBJECT','INSERT') AS dml";
                    await using var reader = await permCmd.ExecuteReaderAsync();
                    Assert.True(await reader.ReadAsync());
                    Assert.Equal(0, reader.GetInt32(0));
                    Assert.Equal(1, reader.GetInt32(1));
                }
                finally { await conn.CloseAsync(); }
            }

            // Enrolamiento con DeviceGuard y ticket de un solo uso
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/device/templates")).StatusCode);
            var ticketResp = await _client.PostAsync($"/admin/employees/{employeeId}/enrollment-ticket", null);
            Assert.Equal(HttpStatusCode.Created, ticketResp.StatusCode);
            using var ticketDoc = JsonDocument.Parse(await ticketResp.Content.ReadAsStringAsync());
            var ticket = ticketDoc.RootElement.GetProperty("ticket").GetString()!;

            var deviceClient = _factory.CreateClient();
            deviceClient.DefaultRequestHeaders.Add("X-Device-Token", _env["DEVICE_TOKEN"]);

            // Bloquea cabecera Origin en rutas exclusivas del puente
            var originReq = new HttpRequestMessage(HttpMethod.Get, "/device/templates");
            originReq.Headers.Add("Origin", "http://localhost:5173");
            Assert.Equal(HttpStatusCode.Unauthorized, (await deviceClient.SendAsync(originReq)).StatusCode);

            var authzResp = await deviceClient.PostAsJsonAsync("/device/enrollments/authorize", new { ticket });
            Assert.Equal(HttpStatusCode.OK, authzResp.StatusCode);
            var enrollPayload = new { ticket, fmd = $"SIMULATED-FMD:net8-{marker}", mode = "simulation" };
            var enrollResp = await deviceClient.PostAsJsonAsync("/device/enrollments", enrollPayload);
            Assert.Equal(HttpStatusCode.Created, enrollResp.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await deviceClient.PostAsJsonAsync("/device/enrollments", enrollPayload)).StatusCode);

            // Verifica FMD cifrado en BD
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SchoolAttendanceDbContext>();
                var fmd = await db.Biometrics.Where(b => b.EmployeeId == employeeId).Select(b => b.EncryptedFmd).FirstAsync();
                Assert.DoesNotContain("SIMULATED-FMD", fmd);
                Assert.Equal(3, fmd.Split('.').Length);
            }

            // Bloquea simulación cuando se deshabilita
            var runtimeSettings = _factory.Services.GetRequiredService<RuntimeSettings>();
            runtimeSettings.AllowSimulation = false;
            try
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId))).StatusCode);
            }
            finally { runtimeSettings.AllowSimulation = true; }

            // Rechaza firma falsificada y evidencia antigua
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.PostAsJsonAsync("/attendance/mark", new { deviceId = _env["DEVICE_ID"], employeeId, captureId = Guid.NewGuid(), capturedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"), mode = "simulation", signature = new string('0', 64) })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId, capturedAt: DateTimeOffset.UtcNow.AddMinutes(-2)))).StatusCode);

            // Stored Procedure usp_Attendance_RegisterMark: IN, reintento idempotente, cambio horario, OUT
            var firstMarkPayload = SignedMark(employeeId);
            var markA = await anonClient.PostAsJsonAsync("/attendance/mark", firstMarkPayload);
            Assert.Equal(HttpStatusCode.Created, markA.StatusCode);
            using var markADoc = JsonDocument.Parse(await markA.Content.ReadAsStringAsync());
            var markAId = markADoc.RootElement.GetProperty("id").GetGuid();
            Assert.Equal("IN", markADoc.RootElement.GetProperty("direction").GetString());
            Assert.Equal("12:45", markADoc.RootElement.GetProperty("scheduledExit").GetString());

            Assert.Equal(HttpStatusCode.OK, (await _client.PatchAsJsonAsync($"/admin/employees/{employeeId}", new { scheduledExit = "13:00" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PatchAsJsonAsync($"/admin/employees/{employeeId}", new { scheduledExit = "14:00" })).StatusCode);

            var retryA = await anonClient.PostAsJsonAsync("/attendance/mark", firstMarkPayload);
            Assert.Equal(HttpStatusCode.Created, retryA.StatusCode);
            using var retryADoc = JsonDocument.Parse(await retryA.Content.ReadAsStringAsync());
            Assert.Equal(markAId, retryADoc.RootElement.GetProperty("id").GetGuid());
            Assert.Equal("12:45", retryADoc.RootElement.GetProperty("scheduledExit").GetString());
            Assert.True(retryADoc.RootElement.GetProperty("duplicate").GetBoolean());

            var markB = await anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId));
            Assert.Equal(HttpStatusCode.Created, markB.StatusCode);
            using var markBDoc = JsonDocument.Parse(await markB.Content.ReadAsStringAsync());
            Assert.Equal("OUT", markBDoc.RootElement.GetProperty("direction").GetString());
            Assert.Equal("13:00", markBDoc.RootElement.GetProperty("scheduledExit").GetString());

            // Dos capturas concurrentes serializadas por SP SERIALIZABLE
            var concurrent = await Task.WhenAll(
                anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId)),
                anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId)));
            Assert.All(concurrent, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            var dirs = new List<string>();
            foreach (var r in concurrent)
            {
                using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
                dirs.Add(d.RootElement.GetProperty("direction").GetString()!);
            }
            dirs.Sort();
            Assert.Equal(["IN", "OUT"], dirs);

            // Intervalo mínimo respetado por SP
            runtimeSettings.MinMarkIntervalSeconds = 30;
            try
            {
                Assert.Equal(HttpStatusCode.Conflict, (await anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId))).StatusCode);
            }
            finally { runtimeSettings.MinMarkIntervalSeconds = 0; }

            // Stored Procedures de Reportes
            var empReport = await _client.GetAsync($"/admin/reports/employees?employeeId={employeeId}");
            Assert.Equal(HttpStatusCode.OK, empReport.StatusCode);
            using var empRepDoc = JsonDocument.Parse(await empReport.Content.ReadAsStringAsync());
            var row = empRepDoc.RootElement.GetProperty("items")[0];
            Assert.Equal(employeeId, row.GetProperty("employeeId").GetGuid());
            Assert.Equal(4, row.GetProperty("totalMarks").GetInt32());
            Assert.Equal(2, row.GetProperty("entries").GetInt32());
            Assert.Equal(2, row.GetProperty("exits").GetInt32());

            var dailyReport = await _client.GetAsync("/admin/reports/daily");
            Assert.Equal(HttpStatusCode.OK, dailyReport.StatusCode);
            using var dailyDoc = JsonDocument.Parse(await dailyReport.Content.ReadAsStringAsync());
            Assert.True(dailyDoc.RootElement.GetProperty("summary").GetProperty("totalMarks").GetInt32() >= 4);

            // Cambiar contraseña revoca JWT anterior y desactivar revoca la nueva sesión
            var secEmail = $"net8-{marker}@escuela.local";
            var secPass = "IntegrationTest123!";
            var secNewPass = "IntegrationNew456!";
            var secCreate = await _client.PostAsJsonAsync("/admin/users", new { email = secEmail, password = secPass });
            Assert.Equal(HttpStatusCode.Created, secCreate.StatusCode);
            using var secDoc = JsonDocument.Parse(await secCreate.Content.ReadAsStringAsync());
            var secId = secDoc.RootElement.GetProperty("id").GetGuid();
            Assert.False(secDoc.RootElement.TryGetProperty("passwordHash", out _));

            var secToken = await LoginAsync(secEmail, secPass);
            var secClient = _factory.CreateClient();
            secClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secToken);
            Assert.Equal(HttpStatusCode.OK, (await secClient.PostAsJsonAsync("/auth/password", new { currentPassword = secPass, newPassword = secNewPass })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await secClient.GetAsync("/auth/me")).StatusCode);

            var reloginToken = await LoginAsync(secEmail, secNewPass);
            Assert.Equal(HttpStatusCode.OK, (await _client.DeleteAsync($"/admin/users/{secId}")).StatusCode);
            secClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reloginToken);
            Assert.Equal(HttpStatusCode.Unauthorized, (await secClient.GetAsync("/auth/me")).StatusCode);

            // Revocar consentimiento elimina huella
            Assert.Equal(HttpStatusCode.OK, (await _client.PatchAsJsonAsync($"/admin/employees/{employeeId}", new { consentSignature = (string?)null })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await anonClient.PostAsJsonAsync("/attendance/mark", SignedMark(employeeId))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsync($"/admin/employees/{employeeId}/enrollment-ticket", null)).StatusCode);
        }
        finally
        {
            await _client.DeleteAsync($"/admin/employees/{employeeId}");
        }
    }
}

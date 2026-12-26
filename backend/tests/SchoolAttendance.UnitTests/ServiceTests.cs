using SchoolAttendance.Application.DTOs;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Application.Services;
using SchoolAttendance.Application.Validators;
using SchoolAttendance.Domain.Entities;
using SchoolAttendance.Domain.Exceptions;
using SchoolAttendance.Domain.Interfaces;
using SchoolAttendance.Infrastructure.Security;
using Xunit;

namespace SchoolAttendance.UnitTests;

public sealed class ServiceTests
{
    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow => utcNow;
    }

    private sealed class FakeAuthRepository : IAuthRepository
    {
        public AdminUser? User { get; set; }
        public string? LastPasswordHash { get; private set; }
        public Task<AdminUser?> FindByEmailAsync(string email, CancellationToken ct = default)
            => Task.FromResult(User is not null && User.Email == email ? User : null);
        public Task<AdminUser?> FindByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(User is not null && User.Id == id ? User : null);
        public Task ChangePasswordAsync(Guid id, string newPasswordHash, CancellationToken ct = default)
        {
            LastPasswordHash = newPasswordHash;
            if (User is not null && User.Id == id)
            {
                User.PasswordHash = newPasswordHash;
                User.TokenVersion++;
            }
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdminRepository : IAdminRepository
    {
        public SchoolConfig School { get; set; } = new() { Id = 1, Name = "Centro Educativo", TimeZone = "America/Guatemala" };
        public Task<PagedResult<EmployeeListItem>> GetEmployeesAsync(int page, int limit, string? search, CancellationToken ct = default)
            => Task.FromResult(new PagedResult<EmployeeListItem>([], 0, page, limit));
        public Task<string?> GetEmployeeEncryptedPhotoAsync(Guid id, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<EmployeeListItem> CreateEmployeeAsync(string fullName, string position, string? scheduledExit, string? consentSignature, string encryptedPhoto, CancellationToken ct = default)
            => Task.FromResult(new EmployeeListItem(Guid.NewGuid(), DateTime.UtcNow, "EMP-000001", fullName, position, true, consentSignature, consentSignature is null ? null : DateTime.UtcNow, consentSignature is null ? null : "1.0", scheduledExit, true, false, null));
        public Task<EmployeeListItem> UpdateEmployeeAsync(Guid id, bool hasFullName, string? fullName, bool hasPosition, string? position, bool hasScheduledExit, string? scheduledExit, bool hasActive, bool active, bool hasConsentSignature, string? consentSignature, bool hasEncryptedPhoto, string? encryptedPhoto, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<PagedResult<AttendanceListItem>> GetAttendanceAsync(int page, int limit, Guid? employeeId, DateOnly? date, CancellationToken ct = default)
            => Task.FromResult(new PagedResult<AttendanceListItem>([], 0, page, limit));
        public Task<SchoolConfig> GetSchoolAsync(CancellationToken ct = default) => Task.FromResult(School);
        public Task<SchoolConfig> UpdateSchoolAsync(string name, string timeZone, CancellationToken ct = default)
        {
            School = new SchoolConfig { Id = 1, Name = name, TimeZone = timeZone };
            return Task.FromResult(School);
        }
        public Task<IReadOnlyList<AdminUserView>> GetAdminsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AdminUserView>>([]);
        public Task<AdminUserView> CreateAdminAsync(string email, string passwordHash, CancellationToken ct = default)
            => Task.FromResult(new AdminUserView(Guid.NewGuid(), DateTime.UtcNow, email, true, 0));
        public Task DeactivateAdminAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task<SummarySnapshot> GetSummaryAsync(DateOnly date, CancellationToken ct = default)
            => Task.FromResult(new SummarySnapshot(1, 1, 2, 1, date.ToString("yyyy-MM-dd")));
    }

    private sealed class FakeReportRepository : IReportRepository
    {
        public IReadOnlyList<EmployeeAttendanceReportRow> EmployeeRows { get; set; } = [];
        public IReadOnlyList<DailyPunctualityRow> DailyRows { get; set; } = [];
        public Task<IReadOnlyList<EmployeeAttendanceReportRow>> GetEmployeeSummaryReportAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct = default)
            => Task.FromResult(EmployeeRows);
        public Task<IReadOnlyList<DailyPunctualityRow>> GetDailyPunctualityTrendAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
            => Task.FromResult(DailyRows);
    }

    private sealed class FakePhotoNormalizer : IPhotoNormalizer
    {
        public string Normalize(string? dataUrl) => "data:image/jpeg;base64,normalized";
    }

    [Fact]
    public async Task AuthService_LoginAndChangePassword_IncrementsTokenVersion()
    {
        var hasher = new ScryptPasswordHasher();
        var jwt = new JwtTokenService(new string('d', 64));
        var repo = new FakeAuthRepository
        {
            User = new AdminUser
            {
                Id = Guid.NewGuid(),
                Email = "admin@escuela.local",
                PasswordHash = hasher.Hash("InitialPass123!"),
                Active = true,
                TokenVersion = 0
            }
        };
        var service = new AuthService(repo, hasher, jwt, new LoginRequestValidator(), new ChangePasswordRequestValidator());

        var login = await service.LoginAsync(new LoginRequest("ADMIN@escuela.local", "InitialPass123!"));
        Assert.Equal("admin@escuela.local", login.Email);
        Assert.Equal(900, login.ExpiresIn);

        await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(new LoginRequest("admin@escuela.local", "WrongPass123!")));
        await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(new LoginRequest("missing@escuela.local", "InitialPass123!")));

        var changed = await service.ChangePasswordAsync(repo.User.Id, new ChangePasswordRequest("InitialPass123!", "UpdatedPass456!"));
        Assert.Contains("Contraseña cambiada", changed.Message);
        Assert.Equal(1, repo.User.TokenVersion);
        Assert.True(hasher.Verify("UpdatedPass456!", repo.LastPasswordHash!));
    }

    [Fact]
    public async Task AdminService_EnforcesRulesWithoutDatabase()
    {
        var repo = new FakeAdminRepository();
        var crypto = new AesGcmCryptoService(new string('a', 64), new string('b', 64));
        var service = new AdminService(
            repo,
            new FakePhotoNormalizer(),
            crypto,
            new ScryptPasswordHasher(),
            new FixedClock(DateTimeOffset.Parse("2026-10-11T02:00:00Z").UtcDateTime),
            new CreateEmployeeRequestValidator(),
            new UpdateEmployeeCommandValidator(),
            new UpdateSchoolRequestValidator(),
            new CreateAdminRequestValidator());

        var adminId = Guid.NewGuid();
        await Assert.ThrowsAsync<ForbiddenException>(() => service.DeactivateAdminAsync(adminId, adminId));
        await Assert.ThrowsAsync<BadRequestException>(() => service.GetEmployeesAsync(0, 10, null));
        await Assert.ThrowsAsync<BadRequestException>(() => service.GetAttendanceAsync(1, 10, null, "2026-13-45"));
        await Assert.ThrowsAsync<BadRequestException>(() => service.UpdateSchoolAsync(new UpdateSchoolRequest("Escuela", "Invalid/Zone")));

        var summary = await service.GetSummaryAsync();
        Assert.Equal("2026-10-10", summary.Date);
    }

    [Fact]
    public async Task ReportService_CalculatesPunctualityRateAndValidatesDateRange()
    {
        var reports = new FakeReportRepository
        {
            DailyRows =
            [
                new DailyPunctualityRow(new DateOnly(2026, 12, 26), 2, 4, 2, 2, 1, 1, 0, 1),
                new DailyPunctualityRow(new DateOnly(2026, 12, 25), 2, 4, 2, 2, 2, 0, 0, 0)
            ]
        };
        var service = new ReportService(reports, new FakeAdminRepository(), new FixedClock(new DateTime(2026, 12, 26, 16, 0, 0, DateTimeKind.Utc)));

        var daily = await service.GetDailyTrendAsync("2026-12-01", "2026-12-26");
        Assert.Equal(8, daily.Summary.TotalMarks);
        Assert.Equal(3, daily.Summary.OnTimeCount);
        Assert.Equal(1, daily.Summary.LateCount);
        Assert.Equal(75.0m, daily.Summary.PunctualityRate);

        await Assert.ThrowsAsync<BadRequestException>(() => service.GetDailyTrendAsync("2026-12-27", "2026-12-26"));
        await Assert.ThrowsAsync<BadRequestException>(() => service.GetDailyTrendAsync("2025-01-01", "2026-12-26"));
    }
}

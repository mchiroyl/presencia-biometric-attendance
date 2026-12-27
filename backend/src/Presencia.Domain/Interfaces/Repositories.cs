using Presencia.Domain.Entities;

namespace Presencia.Domain.Interfaces;

public sealed record EmployeeListItem(
    Guid Id,
    DateTime CreatedAt,
    string Code,
    string FullName,
    string Position,
    bool Active,
    string? ConsentSignature,
    DateTime? ConsentSignedAt,
    string? ConsentVersion,
    string? ScheduledExit,
    bool HasPhoto,
    bool HasBiometric,
    string? BiometricMode);

public sealed record AttendanceListEmployee(Guid Id, string Code, string FullName);

public sealed record AttendanceListItem(
    Guid Id,
    DateTime CreatedAt,
    long Sequence,
    Guid EmployeeId,
    Guid CaptureId,
    string DeviceId,
    DateTime CapturedAt,
    DateOnly WorkDate,
    string Direction,
    string Mode,
    string? TrafficLight,
    string? ScheduledExit,
    int? DeviationMinutes,
    AttendanceListEmployee Employee);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int Limit);

public sealed record SummarySnapshot(int Employees, int Enrolled, int Marks, int PresentToday, string Date);

public sealed record AdminUserView(Guid Id, DateTime CreatedAt, string Email, bool Active, int TokenVersion);

public sealed record MarkResult(
    Guid Id,
    DateTime CreatedAt,
    long Sequence,
    Guid EmployeeId,
    Guid CaptureId,
    string DeviceId,
    DateTime CapturedAt,
    DateOnly WorkDate,
    string Direction,
    string Mode,
    string? TrafficLight,
    string? ScheduledExit,
    int? DeviationMinutes,
    string EmployeeName,
    bool Duplicate);

public sealed record TemplateItem(Guid EmployeeId, string Fmd, string Mode);

public sealed record EmployeeAttendanceReportRow(
    Guid EmployeeId,
    string Code,
    string FullName,
    string Position,
    string? ScheduledExit,
    int TotalMarks,
    int Entries,
    int Exits,
    int OnTimeCount,
    int LateCount,
    int VeryLateCount,
    int EarlyExitCount,
    int TotalDeviationMinutes,
    decimal AverageDeviationMinutes);

public sealed record DailyPunctualityRow(
    DateOnly WorkDate,
    int PresentEmployees,
    int TotalMarks,
    int Entries,
    int Exits,
    int OnTimeCount,
    int LateCount,
    int VeryLateCount,
    int EarlyExitCount);

public interface IAuthRepository
{
    Task<AdminUser?> FindByEmailAsync(string email, CancellationToken ct = default);
    Task<AdminUser?> FindByIdAsync(Guid id, CancellationToken ct = default);
    Task ChangePasswordAsync(Guid id, string newPasswordHash, CancellationToken ct = default);
}

public interface IAdminRepository
{
    Task<PagedResult<EmployeeListItem>> GetEmployeesAsync(int page, int limit, string? search, CancellationToken ct = default);
    Task<string?> GetEmployeeEncryptedPhotoAsync(Guid id, CancellationToken ct = default);
    Task<EmployeeListItem> CreateEmployeeAsync(string fullName, string position, string? scheduledExit, string? consentSignature, string encryptedPhoto, CancellationToken ct = default);
    Task<EmployeeListItem> UpdateEmployeeAsync(
        Guid id,
        bool hasFullName, string? fullName,
        bool hasPosition, string? position,
        bool hasScheduledExit, string? scheduledExit,
        bool hasActive, bool active,
        bool hasConsentSignature, string? consentSignature,
        bool hasEncryptedPhoto, string? encryptedPhoto,
        CancellationToken ct = default);
    Task<PagedResult<AttendanceListItem>> GetAttendanceAsync(int page, int limit, Guid? employeeId, DateOnly? date, CancellationToken ct = default);
    Task<OrganizationConfig> GetOrganizationAsync(CancellationToken ct = default);
    Task<OrganizationConfig> UpdateOrganizationAsync(string name, string timeZone, CancellationToken ct = default);
    Task<IReadOnlyList<AdminUserView>> GetAdminsAsync(CancellationToken ct = default);
    Task<AdminUserView> CreateAdminAsync(string email, string passwordHash, CancellationToken ct = default);
    Task DeactivateAdminAsync(Guid id, CancellationToken ct = default);
    Task<SummarySnapshot> GetSummaryAsync(DateOnly date, CancellationToken ct = default);
}

public interface IAttendanceRepository
{
    Task<MarkResult> RegisterMarkAsync(
        Guid employeeId,
        Guid captureId,
        string deviceId,
        DateTime capturedAtUtc,
        string mode,
        int minIntervalSeconds,
        DateTime serverNowUtc,
        CancellationToken ct = default);
}

public interface IBiometricRepository
{
    Task<Guid> AuthorizeEnrollmentAsync(Guid employeeId, string tokenHash, DateTime nowUtc, CancellationToken ct = default);
    Task IssueTicketAsync(Guid employeeId, string tokenHash, Guid adminId, int adminVersion, DateTime expiresAtUtc, CancellationToken ct = default);
    Task<Guid> EnrollAsync(Guid employeeId, string tokenHash, string encryptedFmd, string format, string mode, DateTime nowUtc, CancellationToken ct = default);
    Task<IReadOnlyList<(Guid EmployeeId, string EncryptedFmd, string Mode)>> GetActiveEncryptedTemplatesAsync(bool allowSimulation, CancellationToken ct = default);
}

public interface IReportRepository
{
    Task<IReadOnlyList<EmployeeAttendanceReportRow>> GetEmployeeSummaryReportAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct = default);
    Task<IReadOnlyList<DailyPunctualityRow>> GetDailyPunctualityTrendAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}

public interface IHealthRepository
{
    Task<bool> CanConnectAsync(CancellationToken ct = default);
}

using System.Text.Json.Serialization;

namespace SchoolAttendance.Application.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoginRequest(string Email, string Password);

public sealed record LoginResponse(string AccessToken, int ExpiresIn, string Email);

public sealed record MeResponse(string Email);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record MessageResponse(string Message);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateEmployeeRequest(
    string PhotoDataUrl,
    string FullName,
    string? Position = null,
    string? ScheduledExit = null,
    string? ConsentSignature = null);

public sealed record UpdateEmployeeCommand(
    bool HasFullName, string? FullName,
    bool HasPosition, string? Position,
    bool HasScheduledExit, string? ScheduledExit,
    bool HasActive, bool Active,
    bool HasConsentSignature, string? ConsentSignature,
    bool HasPhotoDataUrl, string? PhotoDataUrl);

public sealed record EmployeePhotoResponse(string? PhotoDataUrl);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateSchoolRequest(string Name, string TimeZone);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateAdminRequest(string Email, string Password);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MarkAttendanceRequest(
    string DeviceId,
    Guid EmployeeId,
    Guid CaptureId,
    string CapturedAt,
    string Mode,
    string Signature);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EnrollmentRequest(string Ticket, string Fmd, string Mode);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EnrollmentAuthorizationRequest(string Ticket);

public sealed record EnrollmentTicketResponse(string Ticket, int ExpiresIn);
public sealed record EnrollmentAuthorizationResponse(Guid EmployeeId);
public sealed record EnrollmentCompletedResponse(Guid EmployeeId, string Message, string Mode);

public sealed record EmployeeReportResponse(
    string From,
    string To,
    IReadOnlyList<Domain.Interfaces.EmployeeAttendanceReportRow> Items);

public sealed record DailyReportSummary(
    int TotalMarks,
    int TotalEntries,
    int TotalExits,
    int OnTimeCount,
    int LateCount,
    int VeryLateCount,
    int EarlyExitCount,
    decimal PunctualityRate);

public sealed record DailyReportResponse(
    string From,
    string To,
    DailyReportSummary Summary,
    IReadOnlyList<Domain.Interfaces.DailyPunctualityRow> Days);

public sealed record HealthResponse(string Status, string Database, bool Simulation);

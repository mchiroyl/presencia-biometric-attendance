namespace SchoolAttendance.Domain.Entities;

public sealed class AdminUser
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool Active { get; set; } = true;
    public int TokenVersion { get; set; }
}

public sealed class SchoolConfig
{
    public int Id { get; set; } = 1;
    public string Name { get; set; } = "Centro Educativo";
    public string TimeZone { get; set; } = "America/Guatemala";
}

public sealed class Employee
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Code { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;
    public bool Active { get; set; } = true;
    public string? ConsentSignature { get; set; }
    public DateTime? ConsentSignedAt { get; set; }
    public string? ConsentVersion { get; set; }
    public string? ScheduledExit { get; set; }
    public bool HasPhoto { get; set; }
    public string? EncryptedPhoto { get; set; }
}

public sealed class Biometric
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string EncryptedFmd { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public string Mode { get; set; } = "hardware";
}

public sealed class Attendance
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public long Sequence { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public Guid CaptureId { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public DateTime CapturedAt { get; set; }
    public DateOnly SchoolDate { get; set; }
    public string Direction { get; set; } = "IN";
    public string Mode { get; set; } = "hardware";
    public string? TrafficLight { get; set; }
    public string? ScheduledExit { get; set; }
    public int? DeviationMinutes { get; set; }
}

public sealed class EnrollmentTicket
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public Guid AdminId { get; set; }
    public AdminUser? Admin { get; set; }
    public int AdminVersion { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

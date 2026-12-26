namespace SchoolAttendance.Application.Ports;

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string encodedHash);
}

public interface ICryptoService
{
    string Encrypt(string plainText);
    string Decrypt(string cipherText);
    string Sha256Hex(string input);
    string SignAssertion(string deviceId, string employeeId, string captureId, string capturedAt, string mode);
    bool VerifyAssertion(string deviceId, string employeeId, string captureId, string capturedAt, string mode, string signature, DateTime nowUtc);
    bool ConstantTimeEquals(string a, string b);
}

public sealed record AdminTokenClaims(Guid AdminId, int TokenVersion);

public interface IJwtTokenService
{
    string IssueAdminToken(Guid adminId, int tokenVersion, TimeSpan lifetime);
    AdminTokenClaims ValidateAdminToken(string token);
    string IssueEnrollmentTicket(Guid employeeId, TimeSpan lifetime);
    Guid ValidateEnrollmentTicket(string ticket);
}

public interface IPhotoNormalizer
{
    string Normalize(string? dataUrl);
}

public sealed class RuntimeSettings
{
    public required string DeviceId { get; init; }
    public required int MinMarkIntervalSeconds { get; set; }
    public bool AllowSimulation { get; set; }
    public required string DefaultTimeZone { get; init; }
    public required string DeviceToken { get; init; }
    public required string[] AllowedOrigins { get; init; }
}

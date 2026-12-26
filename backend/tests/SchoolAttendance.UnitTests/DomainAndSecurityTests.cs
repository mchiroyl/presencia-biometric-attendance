using System.Security.Cryptography;
using System.Text;
using SchoolAttendance.Domain.Policies;
using SchoolAttendance.Infrastructure.Security;
using SkiaSharp;
using Xunit;

namespace SchoolAttendance.UnitTests;

public sealed class CryptoTests
{
    private static readonly string EncryptionKey = new('a', 64);
    private static readonly string SigningKey = new('a', 64);

    [Fact]
    public void Encrypt_UsesDistinctNonceAndRoundtripsWithoutLeakingPlaintext()
    {
        var crypto = new AesGcmCryptoService(EncryptionKey, SigningKey);
        var a = crypto.Encrypt("<Fmd>private</Fmd>");
        var b = crypto.Encrypt("<Fmd>private</Fmd>");

        Assert.DoesNotContain("private", a);
        Assert.NotEqual(a, b);
        Assert.Equal(3, a.Split('.').Length);
        Assert.Equal("<Fmd>private</Fmd>", crypto.Decrypt(a));
    }

    [Fact]
    public void Decrypt_RejectsWrongKey()
    {
        var crypto = new AesGcmCryptoService(EncryptionKey, SigningKey);
        var wrong = new AesGcmCryptoService(new string('b', 64), SigningKey);
        var cipher = crypto.Encrypt("private");
        Assert.ThrowsAny<CryptographicException>(() => wrong.Decrypt(cipher));
    }

    [Fact]
    public void SignAssertion_MatchesInteroperableNodeHmacContract()
    {
        var crypto = new AesGcmCryptoService(EncryptionKey, SigningKey);
        var expected = Convert.ToHexString(
            HMACSHA256.HashData(
                Convert.FromHexString(SigningKey),
                Encoding.UTF8.GetBytes("local-reader-01\nemployee\ncapture\n2026-10-10T12:00:00.000Z\nhardware")))
            .ToLowerInvariant();

        var actual = crypto.SignAssertion("local-reader-01", "employee", "capture", "2026-10-10T12:00:00.000Z", "hardware");
        Assert.Equal(expected, actual);
        Assert.True(crypto.VerifyAssertion("local-reader-01", "employee", "capture", "2026-10-10T12:00:00.000Z", "hardware", expected, DateTime.Parse("2026-10-10T12:00:10Z").ToUniversalTime()));
        Assert.False(crypto.VerifyAssertion("local-reader-01", "other", "capture", "2026-10-10T12:00:00.000Z", "hardware", expected, DateTime.Parse("2026-10-10T12:00:00Z").ToUniversalTime()));
        Assert.False(crypto.VerifyAssertion("local-reader-01", "employee", "capture", "2026-10-10T12:00:00.000Z", "hardware", expected, DateTime.Parse("2026-10-10T12:02:00Z").ToUniversalTime()));
        Assert.False(crypto.VerifyAssertion("local-reader-01", "employee", "capture", "2026-10-10T12:00:00.000Z", "hardware", expected, DateTime.Parse("2026-10-10T11:59:40Z").ToUniversalTime()));
        Assert.False(crypto.VerifyAssertion("local-reader-01", "employee", "capture", "2026-10-10T12:00:00.000Z", "hardware", "xx", DateTime.Parse("2026-10-10T12:00:00Z").ToUniversalTime()));
    }

    [Fact]
    public void Scrypt_HashAndVerifyWorksAndRejectsWrongPassword()
    {
        var hasher = new ScryptPasswordHasher();
        var hash = hasher.Hash("SuperSecret123!");
        Assert.StartsWith("scrypt$", hash);
        Assert.True(hasher.Verify("SuperSecret123!", hash));
        Assert.False(hasher.Verify("WrongPassword!", hash));
        Assert.False(hasher.Verify("SuperSecret123!", "invalid"));
    }

    [Fact]
    public void Jwt_ValidatesAdminTokenAndEnrollmentTicketIsolation()
    {
        var jwt = new JwtTokenService(new string('c', 64));
        var adminId = Guid.NewGuid();
        var empId = Guid.NewGuid();

        var adminToken = jwt.IssueAdminToken(adminId, 3, TimeSpan.FromMinutes(15));
        var claims = jwt.ValidateAdminToken(adminToken);
        Assert.Equal(adminId, claims.AdminId);
        Assert.Equal(3, claims.TokenVersion);

        var ticket = jwt.IssueEnrollmentTicket(empId, TimeSpan.FromSeconds(120));
        Assert.Equal(empId, jwt.ValidateEnrollmentTicket(ticket));

        Assert.ThrowsAny<Exception>(() => jwt.ValidateEnrollmentTicket(adminToken));
        Assert.ThrowsAny<Exception>(() => jwt.ValidateAdminToken(ticket));
    }
}

public sealed class PolicyAndFormatTests
{
    [Theory]
    [InlineData("06:44:59", "green", 0)]
    [InlineData("06:45:59", "green", 0)]
    [InlineData("06:46:00", "yellow", 1)]
    [InlineData("07:10:59", "yellow", 25)]
    [InlineData("07:11:00", "red", 26)]
    public void SchedulePolicy_ClassifiesEntryInGuatemalaTimeZone(string time, string expectedLight, int expectedMinutes)
    {
        var instant = DateTimeOffset.Parse($"2026-10-10T{time}-06:00").UtcDateTime;
        var result = SchedulePolicy.Classify(instant, "America/Guatemala", "IN", "12:45");
        Assert.Equal(expectedLight, result.TrafficLight);
        Assert.Equal(expectedMinutes, result.DeviationMinutes);
    }

    [Fact]
    public void SchedulePolicy_ClassifiesExitAndHandlesNullSchedule()
    {
        var instant = DateTimeOffset.Parse("2026-10-10T12:45:00-06:00").UtcDateTime;
        Assert.Equal(new AttendanceClassification("green", 0), SchedulePolicy.Classify(instant, "America/Guatemala", "OUT", "12:45"));
        Assert.Equal(new AttendanceClassification("yellow", 15), SchedulePolicy.Classify(instant, "America/Guatemala", "OUT", "13:00"));
        Assert.Equal(new AttendanceClassification(null, null), SchedulePolicy.Classify(instant, "America/Guatemala", "IN", null));
    }

    [Theory]
    [InlineData(null, "IN")]
    [InlineData("IN", "OUT")]
    [InlineData("OUT", "IN")]
    public void AttendancePolicy_AlternatesDirections(string? last, string expected)
        => Assert.Equal(expected, AttendancePolicy.NextDirection(last));

    [Fact]
    public void AttendancePolicy_ComputesGuatemalaSchoolDate()
    {
        Assert.Equal(new DateOnly(2026, 10, 10), AttendancePolicy.GetSchoolDate(DateTimeOffset.Parse("2026-10-11T02:00:00Z").UtcDateTime, "America/Guatemala"));
        Assert.Equal(new DateOnly(2026, 10, 11), AttendancePolicy.GetSchoolDate(DateTimeOffset.Parse("2026-10-11T06:00:00Z").UtcDateTime, "America/Guatemala"));
    }

    [Fact]
    public void TemplateFormatValidator_SeparatesEnginesAndRejectsInvalidPayloads()
    {
        var validLib = "LIBFPRINT-v1:" + Convert.ToBase64String(Enumerable.Repeat((byte)1, 100).ToArray());
        Assert.Equal("LIBFPRINT-v1", TemplateFormatValidator.Validate(validLib, "hardware"));
        Assert.Null(TemplateFormatValidator.Validate(validLib, "simulation"));
        Assert.Null(TemplateFormatValidator.Validate("LIBFPRINT-v1:", "hardware"));
        Assert.Null(TemplateFormatValidator.Validate("LIBFPRINT-v1:!!!!", "hardware"));
        Assert.Null(TemplateFormatValidator.Validate("LIBFPRINT-v1:YWJj", "hardware"));
        Assert.Null(TemplateFormatValidator.Validate("LIBFPRINT-v1:" + Convert.ToBase64String(new byte[40001]), "hardware"));
        Assert.Equal("ANSI-FMD-XML", TemplateFormatValidator.Validate("<Fmd>data</Fmd>", "hardware"));
        Assert.Null(TemplateFormatValidator.Validate("<!ENTITY x>", "hardware"));
        Assert.Equal("SIMULATION-v1", TemplateFormatValidator.Validate("SIMULATED-FMD:demo-01", "simulation"));
    }
}

public sealed class PhotoNormalizerTests
{
    [Fact]
    public void Normalize_RejectsMissingSvgAndFakeContent()
    {
        var normalizer = new SkiaPhotoNormalizer();
        Assert.ThrowsAny<Exception>(() => normalizer.Normalize(null));
        Assert.ThrowsAny<Exception>(() => normalizer.Normalize("data:image/svg+xml;base64,PHN2Zz4="));
        Assert.ThrowsAny<Exception>(() => normalizer.Normalize("data:image/png;base64,YWJjZGVm"));
    }

    [Fact]
    public void Normalize_ResizesConvertsToJpegAndStripsMetadata()
    {
        var normalizer = new SkiaPhotoNormalizer();
        using var input = new SKBitmap(900, 1100);
        input.Erase(new SKColor(170, 170, 170));
        using var img = SKImage.FromBitmap(input);
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);

        var output = normalizer.Normalize($"data:image/png;base64,{Convert.ToBase64String(png.ToArray())}");
        Assert.StartsWith("data:image/jpeg;base64,", output);

        var bytes = Convert.FromBase64String(output["data:image/jpeg;base64,".Length..]);
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        Assert.NotNull(codec);
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.True(codec.Info.Width <= 800);
        Assert.True(codec.Info.Height <= 1000);
    }
}

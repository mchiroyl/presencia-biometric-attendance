using System.Globalization;
using System.Text.RegularExpressions;
using FluentValidation;
using Presencia.Application.DTOs;
using TimeZoneConverter;

namespace Presencia.Application.Validators;

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().Length(3, 254).EmailAddress().WithMessage("Correo electrónico inválido.");
        RuleFor(x => x.Password).NotEmpty().Length(1, 128).WithMessage("La contraseña es obligatoria.");
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().Length(1, 128);
        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .Length(12, 128)
            .Matches(@"^(?=.*[A-Za-z])(?=.*\d).+$")
            .WithMessage("La contraseña debe tener al menos 12 caracteres, letras y números.");
    }
}

public sealed class CreateEmployeeRequestValidator : AbstractValidator<CreateEmployeeRequest>
{
    private static readonly string[] AllowedExits = ["12:45", "13:00"];

    public CreateEmployeeRequestValidator()
    {
        RuleFor(x => x.PhotoDataUrl)
            .NotEmpty().WithMessage("La foto de medio cuerpo es obligatoria.")
            .Length(30, 2_800_000).WithMessage("Suba una foto JPG o PNG de hasta 2 MB.");

        RuleFor(x => x.FullName)
            .NotEmpty().Length(2, 120).Matches(@"\S").WithMessage("El nombre completo es obligatorio.");

        RuleFor(x => x.Position)
            .MaximumLength(100)
            .When(x => x.Position is not null);

        RuleFor(x => x.ScheduledExit)
            .Must(v => AllowedExits.Contains(v))
            .WithMessage("La salida permitida debe ser 12:45 o 13:00.")
            .When(x => x.ScheduledExit is not null);

        RuleFor(x => x.ConsentSignature)
            .Length(2, 200).Matches(@"\S")
            .WithMessage("La firma de consentimiento es inválida.")
            .When(x => x.ConsentSignature is not null);
    }
}

public sealed class UpdateEmployeeCommandValidator : AbstractValidator<UpdateEmployeeCommand>
{
    private static readonly string[] AllowedExits = ["12:45", "13:00"];

    public UpdateEmployeeCommandValidator()
    {
        RuleFor(x => x.FullName)
            .NotNull().WithMessage("Campo requerido no admite null")
            .Length(2, 120).Matches(@"\S").WithMessage("Nombre completo inválido.")
            .When(x => x.HasFullName);

        RuleFor(x => x.Position)
            .NotNull().WithMessage("Campo requerido no admite null")
            .MaximumLength(100)
            .When(x => x.HasPosition);

        RuleFor(x => x.PhotoDataUrl)
            .NotNull().WithMessage("La foto de medio cuerpo no puede eliminarse.")
            .Length(30, 2_800_000).WithMessage("Suba una foto JPG o PNG de hasta 2 MB.")
            .When(x => x.HasPhotoDataUrl);

        RuleFor(x => x.ScheduledExit)
            .Must(v => AllowedExits.Contains(v))
            .WithMessage("La salida permitida debe ser 12:45 o 13:00.")
            .When(x => x.HasScheduledExit && x.ScheduledExit is not null);

        RuleFor(x => x.ConsentSignature)
            .Length(2, 200).Matches(@"\S")
            .WithMessage("La firma de consentimiento es inválida.")
            .When(x => x.HasConsentSignature && x.ConsentSignature is not null);
    }
}

public sealed class UpdateOrganizationRequestValidator : AbstractValidator<UpdateOrganizationRequest>
{
    public UpdateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().Length(2, 120).Matches(@"\S").WithMessage("El nombre del centro es obligatorio.");
        RuleFor(x => x.TimeZone)
            .NotEmpty().Length(3, 80)
            .Must(tz => TZConvert.TryGetTimeZoneInfo(tz, out _))
            .WithMessage("Zona horaria IANA inválida.");
    }
}

public sealed class CreateAdminRequestValidator : AbstractValidator<CreateAdminRequest>
{
    public CreateAdminRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().Length(3, 254).EmailAddress().WithMessage("Correo electrónico inválido.");
        RuleFor(x => x.Password)
            .NotEmpty()
            .Length(12, 128)
            .Matches(@"^(?=.*[A-Za-z])(?=.*\d).+$")
            .WithMessage("La contraseña debe tener al menos 12 caracteres, letras y números.");
    }
}

public sealed class MarkAttendanceRequestValidator : AbstractValidator<MarkAttendanceRequest>
{
    public MarkAttendanceRequestValidator()
    {
        RuleFor(x => x.DeviceId).NotEmpty().Matches(@"^[a-zA-Z0-9_-]{1,64}$");
        RuleFor(x => x.EmployeeId).NotEmpty();
        RuleFor(x => x.CaptureId).NotEmpty();
        RuleFor(x => x.CapturedAt)
            .NotEmpty().Length(20, 32)
            .Must(v => DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
            .WithMessage("Fecha de captura inválida.");
        RuleFor(x => x.Mode).Must(m => m is "hardware" or "simulation").WithMessage("Modo inválido.");
        RuleFor(x => x.Signature).NotEmpty().Matches(@"^[a-f0-9]{64}$").WithMessage("Firma inválida.");
    }
}

public sealed class EnrollmentRequestValidator : AbstractValidator<EnrollmentRequest>
{
    public EnrollmentRequestValidator()
    {
        RuleFor(x => x.Ticket).NotEmpty().Length(20, 2048);
        RuleFor(x => x.Fmd).NotEmpty().Length(10, 65536);
        RuleFor(x => x.Mode).Must(m => m is "hardware" or "simulation").WithMessage("Modo inválido.");
    }
}

public sealed class EnrollmentAuthorizationRequestValidator : AbstractValidator<EnrollmentAuthorizationRequest>
{
    public EnrollmentAuthorizationRequestValidator()
    {
        RuleFor(x => x.Ticket).NotEmpty().Length(20, 2048);
    }
}

public static partial class DateParamParser
{
    public static bool TryParseStrictIsoDate(string? value, out DateOnly result)
    {
        result = default;
        if (string.IsNullOrEmpty(value) || !IsoDateRegex().IsMatch(value))
        {
            return false;
        }
        return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex IsoDateRegex();
}

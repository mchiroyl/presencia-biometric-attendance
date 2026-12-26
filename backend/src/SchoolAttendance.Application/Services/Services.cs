using FluentValidation;
using SchoolAttendance.Application.DTOs;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Application.Validators;
using SchoolAttendance.Domain.Entities;
using SchoolAttendance.Domain.Exceptions;
using SchoolAttendance.Domain.Interfaces;
using SchoolAttendance.Domain.Policies;

namespace SchoolAttendance.Application.Services;

internal static class ValidationHelper
{
    public static async Task EnsureValidAsync<T>(IValidator<T> validator, T instance, CancellationToken ct)
    {
        var result = await validator.ValidateAsync(instance, ct);
        if (!result.IsValid)
        {
            var message = string.Join(" ", result.Errors.Select(e => e.ErrorMessage).Distinct());
            throw new BadRequestException(message);
        }
    }
}

public sealed class AuthService(
    IAuthRepository users,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwt,
    IValidator<LoginRequest> loginValidator,
    IValidator<ChangePasswordRequest> passwordValidator)
{
    // Misma operación costosa cuando no existe la cuenta: reduce diferencias de tiempo.
    private static readonly string DummyScryptHash = $"scrypt${new string('0', 32)}${new string('0', 128)}";

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(loginValidator, request, ct);
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await users.FindByEmailAsync(normalizedEmail, ct);
        var valid = passwordHasher.Verify(request.Password, user?.PasswordHash ?? DummyScryptHash);
        if (user is null || !user.Active || !valid)
        {
            throw new UnauthorizedException("Correo o contraseña incorrectos");
        }

        var token = jwt.IssueAdminToken(user.Id, user.TokenVersion, TimeSpan.FromMinutes(15));
        return new LoginResponse(token, 900, user.Email);
    }

    public async Task<MessageResponse> ChangePasswordAsync(Guid adminId, ChangePasswordRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(passwordValidator, request, ct);
        var user = await users.FindByIdAsync(adminId, ct);
        if (user is null || !passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
        {
            throw new UnauthorizedException("Contraseña actual incorrecta");
        }

        await users.ChangePasswordAsync(adminId, passwordHasher.Hash(request.NewPassword), ct);
        return new MessageResponse("Contraseña cambiada. Inicie sesión nuevamente.");
    }
}

public sealed class AdminService(
    IAdminRepository repo,
    IPhotoNormalizer photoNormalizer,
    ICryptoService crypto,
    IPasswordHasher passwordHasher,
    IClock clock,
    IValidator<CreateEmployeeRequest> createEmployeeValidator,
    IValidator<UpdateEmployeeCommand> updateEmployeeValidator,
    IValidator<UpdateSchoolRequest> updateSchoolValidator,
    IValidator<CreateAdminRequest> createAdminValidator)
{
    public Task<PagedResult<EmployeeListItem>> GetEmployeesAsync(int page, int limit, string? search, CancellationToken ct = default)
    {
        ValidatePagination(page, limit, search);
        return repo.GetEmployeesAsync(page, limit, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), ct);
    }

    public async Task<EmployeePhotoResponse> GetPhotoAsync(Guid id, CancellationToken ct = default)
    {
        var encrypted = await repo.GetEmployeeEncryptedPhotoAsync(id, ct);
        return new EmployeePhotoResponse(encrypted is not null ? crypto.Decrypt(encrypted) : null);
    }

    public async Task<EmployeeListItem> CreateEmployeeAsync(CreateEmployeeRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(createEmployeeValidator, request, ct);
        var normalized = photoNormalizer.Normalize(request.PhotoDataUrl);
        var encrypted = crypto.Encrypt(normalized);
        return await repo.CreateEmployeeAsync(
            request.FullName.Trim(),
            request.Position?.Trim() ?? string.Empty,
            request.ScheduledExit,
            request.ConsentSignature?.Trim(),
            encrypted,
            ct);
    }

    public async Task<EmployeeListItem> UpdateEmployeeAsync(Guid id, UpdateEmployeeCommand command, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(updateEmployeeValidator, command, ct);
        string? encryptedPhoto = null;
        if (command.HasPhotoDataUrl)
        {
            var normalized = photoNormalizer.Normalize(command.PhotoDataUrl);
            encryptedPhoto = crypto.Encrypt(normalized);
        }

        return await repo.UpdateEmployeeAsync(
            id,
            command.HasFullName, command.FullName?.Trim(),
            command.HasPosition, command.Position,
            command.HasScheduledExit, command.ScheduledExit,
            command.HasActive, command.Active,
            command.HasConsentSignature, command.ConsentSignature?.Trim(),
            command.HasPhotoDataUrl, encryptedPhoto,
            ct);
    }

    public Task<EmployeeListItem> DeactivateEmployeeAsync(Guid id, CancellationToken ct = default)
        => repo.UpdateEmployeeAsync(
            id,
            hasFullName: false, fullName: null,
            hasPosition: false, position: null,
            hasScheduledExit: false, scheduledExit: null,
            hasActive: true, active: false,
            hasConsentSignature: false, consentSignature: null,
            hasEncryptedPhoto: false, encryptedPhoto: null,
            ct);

    public Task<PagedResult<AttendanceListItem>> GetAttendanceAsync(int page, int limit, Guid? employeeId, string? date, CancellationToken ct = default)
    {
        ValidatePagination(page, limit, null);
        DateOnly? parsedDate = null;
        if (!string.IsNullOrEmpty(date))
        {
            if (!DateParamParser.TryParseStrictIsoDate(date, out var d))
            {
                throw new BadRequestException("Fecha inválida");
            }
            parsedDate = d;
        }
        return repo.GetAttendanceAsync(page, limit, employeeId, parsedDate, ct);
    }

    public Task<SchoolConfig> GetSchoolAsync(CancellationToken ct = default) => repo.GetSchoolAsync(ct);

    public async Task<SchoolConfig> UpdateSchoolAsync(UpdateSchoolRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(updateSchoolValidator, request, ct);
        return await repo.UpdateSchoolAsync(request.Name, request.TimeZone, ct);
    }

    public Task<IReadOnlyList<AdminUserView>> GetAdminsAsync(CancellationToken ct = default) => repo.GetAdminsAsync(ct);

    public async Task<AdminUserView> CreateAdminAsync(CreateAdminRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(createAdminValidator, request, ct);
        return await repo.CreateAdminAsync(request.Email.Trim().ToLowerInvariant(), passwordHasher.Hash(request.Password), ct);
    }

    public Task DeactivateAdminAsync(Guid id, Guid requesterId, CancellationToken ct = default)
    {
        if (id == requesterId)
        {
            throw new ForbiddenException("No puede desactivar su propia cuenta");
        }
        return repo.DeactivateAdminAsync(id, ct);
    }

    public async Task<SummarySnapshot> GetSummaryAsync(CancellationToken ct = default)
    {
        var school = await repo.GetSchoolAsync(ct);
        var today = AttendancePolicy.GetSchoolDate(clock.UtcNow, school.TimeZone);
        return await repo.GetSummaryAsync(today, ct);
    }

    private static void ValidatePagination(int page, int limit, string? search)
    {
        if (page < 1) throw new BadRequestException("El número de página debe ser mayor o igual a 1.");
        if (limit is < 1 or > 100) throw new BadRequestException("El límite debe estar entre 1 y 100.");
        if (search is { Length: > 120 }) throw new BadRequestException("La búsqueda excede 120 caracteres.");
    }
}

public sealed class AttendanceService(
    IAttendanceRepository repo,
    ICryptoService crypto,
    IClock clock,
    RuntimeSettings settings,
    IValidator<MarkAttendanceRequest> validator)
{
    public async Task<MarkResult> MarkAsync(MarkAttendanceRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(validator, request, ct);
        var now = clock.UtcNow;
        var empIdStr = request.EmployeeId.ToString();
        var capIdStr = request.CaptureId.ToString();

        if (request.DeviceId != settings.DeviceId ||
            !crypto.VerifyAssertion(request.DeviceId, empIdStr, capIdStr, request.CapturedAt, request.Mode, request.Signature, now))
        {
            throw new UnauthorizedException("Captura inválida o expirada");
        }

        if (request.Mode == "simulation" && !settings.AllowSimulation)
        {
            throw new ForbiddenException("Simulación deshabilitada");
        }

        var capturedAtUtc = DateTimeOffset.Parse(request.CapturedAt, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime;
        return await repo.RegisterMarkAsync(
            request.EmployeeId,
            request.CaptureId,
            request.DeviceId,
            capturedAtUtc,
            request.Mode,
            settings.MinMarkIntervalSeconds,
            now,
            ct);
    }
}

public sealed class BiometricService(
    IBiometricRepository repo,
    IJwtTokenService jwt,
    ICryptoService crypto,
    IClock clock,
    RuntimeSettings settings,
    IValidator<EnrollmentRequest> enrollValidator,
    IValidator<EnrollmentAuthorizationRequest> authorizeValidator)
{
    public async Task<EnrollmentTicketResponse> IssueTicketAsync(Guid employeeId, Guid adminId, int adminVersion, CancellationToken ct = default)
    {
        var token = jwt.IssueEnrollmentTicket(employeeId, TimeSpan.FromSeconds(120));
        await repo.IssueTicketAsync(employeeId, crypto.Sha256Hex(token), adminId, adminVersion, clock.UtcNow.AddSeconds(120), ct);
        return new EnrollmentTicketResponse(token, 120);
    }

    public async Task<EnrollmentAuthorizationResponse> AuthorizeAsync(EnrollmentAuthorizationRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(authorizeValidator, request, ct);
        var employeeId = jwt.ValidateEnrollmentTicket(request.Ticket);
        var verifiedId = await repo.AuthorizeEnrollmentAsync(employeeId, crypto.Sha256Hex(request.Ticket), clock.UtcNow, ct);
        return new EnrollmentAuthorizationResponse(verifiedId);
    }

    public async Task<EnrollmentCompletedResponse> EnrollAsync(EnrollmentRequest request, CancellationToken ct = default)
    {
        await ValidationHelper.EnsureValidAsync(enrollValidator, request, ct);
        var employeeId = jwt.ValidateEnrollmentTicket(request.Ticket);
        if (request.Mode == "simulation" && !settings.AllowSimulation)
        {
            throw new ForbiddenException("Simulación deshabilitada");
        }

        var format = TemplateFormatValidator.Validate(request.Fmd, request.Mode)
            ?? throw new BadRequestException("Formato de plantilla inválido");

        var encrypted = crypto.Encrypt(request.Fmd);
        var savedId = await repo.EnrollAsync(employeeId, crypto.Sha256Hex(request.Ticket), encrypted, format, request.Mode, clock.UtcNow, ct);
        return new EnrollmentCompletedResponse(savedId, "Huella registrada", request.Mode);
    }

    public async Task<IReadOnlyList<TemplateItem>> GetTemplatesAsync(CancellationToken ct = default)
    {
        var encrypted = await repo.GetActiveEncryptedTemplatesAsync(settings.AllowSimulation, ct);
        return encrypted.Select(t => new TemplateItem(t.EmployeeId, crypto.Decrypt(t.EncryptedFmd), t.Mode)).ToList();
    }
}

public sealed class ReportService(
    IReportRepository reports,
    IAdminRepository admin,
    IClock clock)
{
    public async Task<EmployeeReportResponse> GetEmployeeSummaryAsync(string? from, string? to, Guid? employeeId, CancellationToken ct = default)
    {
        var (fromDate, toDate) = await ResolveRangeAsync(from, to, ct);
        var rows = await reports.GetEmployeeSummaryReportAsync(fromDate, toDate, employeeId, ct);
        return new EmployeeReportResponse(fromDate.ToString("yyyy-MM-dd"), toDate.ToString("yyyy-MM-dd"), rows);
    }

    public async Task<DailyReportResponse> GetDailyTrendAsync(string? from, string? to, CancellationToken ct = default)
    {
        var (fromDate, toDate) = await ResolveRangeAsync(from, to, ct);
        var days = await reports.GetDailyPunctualityTrendAsync(fromDate, toDate, ct);

        var totalMarks = days.Sum(d => d.TotalMarks);
        var totalEntries = days.Sum(d => d.Entries);
        var totalExits = days.Sum(d => d.Exits);
        var onTime = days.Sum(d => d.OnTimeCount);
        var late = days.Sum(d => d.LateCount);
        var veryLate = days.Sum(d => d.VeryLateCount);
        var earlyExit = days.Sum(d => d.EarlyExitCount);
        var evaluatedEntries = onTime + late + veryLate;
        var punctualityRate = evaluatedEntries == 0 ? 0m : Math.Round((decimal)onTime * 100m / evaluatedEntries, 1);

        var summary = new DailyReportSummary(totalMarks, totalEntries, totalExits, onTime, late, veryLate, earlyExit, punctualityRate);
        return new DailyReportResponse(fromDate.ToString("yyyy-MM-dd"), toDate.ToString("yyyy-MM-dd"), summary, days);
    }

    private async Task<(DateOnly From, DateOnly To)> ResolveRangeAsync(string? from, string? to, CancellationToken ct)
    {
        var school = await admin.GetSchoolAsync(ct);
        var today = AttendancePolicy.GetSchoolDate(clock.UtcNow, school.TimeZone);
        var toDate = string.IsNullOrEmpty(to)
            ? today
            : DateParamParser.TryParseStrictIsoDate(to, out var parsedTo)
                ? parsedTo
                : throw new BadRequestException("Fecha final inválida (use YYYY-MM-DD).");

        var fromDate = string.IsNullOrEmpty(from)
            ? toDate.AddDays(-29)
            : DateParamParser.TryParseStrictIsoDate(from, out var parsedFrom)
                ? parsedFrom
                : throw new BadRequestException("Fecha inicial inválida (use YYYY-MM-DD).");

        if (fromDate > toDate)
        {
            throw new BadRequestException("La fecha inicial no puede ser posterior a la fecha final.");
        }

        if (toDate.DayNumber - fromDate.DayNumber > 366)
        {
            throw new BadRequestException("El rango máximo de consulta es de 366 días.");
        }

        return (fromDate, toDate);
    }
}

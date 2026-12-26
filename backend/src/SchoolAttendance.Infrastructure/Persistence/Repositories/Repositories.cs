using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SchoolAttendance.Domain.Entities;
using SchoolAttendance.Domain.Exceptions;
using SchoolAttendance.Domain.Interfaces;
using SchoolAttendance.Domain.Policies;

namespace SchoolAttendance.Infrastructure.Persistence.Repositories;

internal static class SqlErrorHelper
{
    public static bool IsDuplicateKey(Exception ex)
    {
        var sqlEx = ex as SqlException ?? ex.InnerException as SqlException;
        return sqlEx?.Number is 2601 or 2627;
    }
}

public sealed class HealthRepository(SchoolAttendanceDbContext db) : IHealthRepository
{
    public async Task<bool> CanConnectAsync(CancellationToken ct = default)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            var shouldClose = conn.State != ConnectionState.Open;
            if (shouldClose) await conn.OpenAsync(ct);
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT 1";
                _ = await cmd.ExecuteScalarAsync(ct);
                return true;
            }
            finally
            {
                if (shouldClose) await conn.CloseAsync();
            }
        }
        catch
        {
            return false;
        }
    }
}

public sealed class AuthRepository(SchoolAttendanceDbContext db) : IAuthRepository
{
    public Task<AdminUser?> FindByEmailAsync(string email, CancellationToken ct = default)
        => db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, ct);

    public Task<AdminUser?> FindByIdAsync(Guid id, CancellationToken ct = default)
        => db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);

    public async Task ChangePasswordAsync(Guid id, string newPasswordHash, CancellationToken ct = default)
    {
        var updated = await db.AdminUsers
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.PasswordHash, newPasswordHash)
                .SetProperty(u => u.TokenVersion, u => u.TokenVersion + 1), ct);
        if (updated == 0) throw new NotFoundException("Administrador no encontrado");
    }
}

public sealed class AdminRepository(SchoolAttendanceDbContext db) : IAdminRepository
{
    public async Task<PagedResult<EmployeeListItem>> GetEmployeesAsync(int page, int limit, string? search, CancellationToken ct = default)
    {
        var query = db.Employees.AsNoTracking();
        if (!string.IsNullOrEmpty(search))
        {
            var pattern = $"%{search}%";
            query = query.Where(e => EF.Functions.Like(e.FullName, pattern) || EF.Functions.Like(e.Code, pattern));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(e => e.CreatedAt)
            .Skip((page - 1) * limit)
            .Take(limit)
            .Select(e => new
            {
                e.Id, e.CreatedAt, e.Code, e.FullName, e.Position, e.Active,
                e.ConsentSignature, e.ConsentSignedAt, e.ConsentVersion, e.ScheduledExit, e.HasPhoto
            })
            .ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToArray();
        var biometrics = ids.Length == 0
            ? new Dictionary<Guid, string>()
            : await db.Biometrics.AsNoTracking()
                .Where(b => ids.Contains(b.EmployeeId))
                .ToDictionaryAsync(b => b.EmployeeId, b => b.Mode, ct);

        var items = rows.Select(e => new EmployeeListItem(
            e.Id, e.CreatedAt, e.Code, e.FullName, e.Position, e.Active,
            e.ConsentSignature, e.ConsentSignedAt, e.ConsentVersion, e.ScheduledExit, e.HasPhoto,
            biometrics.ContainsKey(e.Id),
            biometrics.GetValueOrDefault(e.Id)))
            .ToList();

        return new PagedResult<EmployeeListItem>(items, total, page, limit);
    }

    public async Task<string?> GetEmployeeEncryptedPhotoAsync(Guid id, CancellationToken ct = default)
    {
        var row = await db.Employees.AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new { e.Id, e.EncryptedPhoto })
            .FirstOrDefaultAsync(ct);
        if (row is null) throw new NotFoundException("Empleado no encontrado");
        return row.EncryptedPhoto;
    }

    public async Task<EmployeeListItem> CreateEmployeeAsync(
        string fullName, string position, string? scheduledExit, string? consentSignature, string encryptedPhoto, CancellationToken ct = default)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // SQL asigna números únicos atómicamente; nunca usar count()+1 ni max()+1 al registrar.
            var conn = db.Database.GetDbConnection();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(tx);
            cmd.CommandText = "SELECT CONVERT(varchar(20), NEXT VALUE FOR dbo.employee_code_sequence)";
            var nextVal = (string)(await cmd.ExecuteScalarAsync(ct))!;
            var code = $"EMP-{nextVal.PadLeft(6, '0')}";

            var now = DateTime.UtcNow;
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                CreatedAt = now,
                Code = code,
                FullName = fullName,
                Position = position,
                ScheduledExit = scheduledExit,
                Active = true,
                ConsentSignature = consentSignature,
                ConsentSignedAt = consentSignature is not null ? now : null,
                ConsentVersion = consentSignature is not null ? "1.0" : null,
                HasPhoto = true,
                EncryptedPhoto = encryptedPhoto
            };

            db.Employees.Add(employee);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new EmployeeListItem(
                employee.Id, employee.CreatedAt, employee.Code, employee.FullName, employee.Position, employee.Active,
                employee.ConsentSignature, employee.ConsentSignedAt, employee.ConsentVersion, employee.ScheduledExit,
                employee.HasPhoto, HasBiometric: false, BiometricMode: null);
        }
        catch (Exception ex) when (SqlErrorHelper.IsDuplicateKey(ex))
        {
            throw new ConflictException("El código o correo ya existe");
        }
    }

    public async Task<EmployeeListItem> UpdateEmployeeAsync(
        Guid id,
        bool hasFullName, string? fullName,
        bool hasPosition, string? position,
        bool hasScheduledExit, string? scheduledExit,
        bool hasActive, bool active,
        bool hasConsentSignature, string? consentSignature,
        bool hasEncryptedPhoto, string? encryptedPhoto,
        CancellationToken ct = default)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            // Lock pesimista sobre el empleado.
            var employee = await db.Employees
                .FromSqlInterpolated($"SELECT * FROM dbo.employees WITH (UPDLOCK, ROWLOCK) WHERE id = {id}")
                .FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Empleado no encontrado");

            if (hasEncryptedPhoto && encryptedPhoto is not null)
            {
                employee.EncryptedPhoto = encryptedPhoto;
                employee.HasPhoto = true;
            }
            if (hasFullName && fullName is not null) employee.FullName = fullName;
            if (hasScheduledExit) employee.ScheduledExit = scheduledExit;
            if (hasPosition && position is not null) employee.Position = position;
            if (hasActive) employee.Active = active;

            if (hasConsentSignature && consentSignature != employee.ConsentSignature)
            {
                employee.ConsentSignature = consentSignature;
                employee.ConsentSignedAt = consentSignature is not null ? DateTime.UtcNow : null;
                employee.ConsentVersion = consentSignature is not null ? "1.0" : null;
            }

            if (!employee.Active || string.IsNullOrEmpty(employee.ConsentSignature))
            {
                await db.Biometrics.Where(b => b.EmployeeId == id).ExecuteDeleteAsync(ct);
                await db.EnrollmentTickets.Where(t => t.EmployeeId == id).ExecuteDeleteAsync(ct);
            }

            await db.SaveChangesAsync(ct);
            var bioMode = await db.Biometrics.AsNoTracking()
                .Where(b => b.EmployeeId == id)
                .Select(b => b.Mode)
                .FirstOrDefaultAsync(ct);

            await tx.CommitAsync(ct);

            return new EmployeeListItem(
                employee.Id, employee.CreatedAt, employee.Code, employee.FullName, employee.Position, employee.Active,
                employee.ConsentSignature, employee.ConsentSignedAt, employee.ConsentVersion, employee.ScheduledExit,
                employee.HasPhoto, bioMode is not null, bioMode);
        }
        catch (Exception ex) when (SqlErrorHelper.IsDuplicateKey(ex))
        {
            throw new ConflictException("El código o correo ya existe");
        }
    }

    public async Task<PagedResult<AttendanceListItem>> GetAttendanceAsync(int page, int limit, Guid? employeeId, DateOnly? date, CancellationToken ct = default)
    {
        var query = db.Attendances.AsNoTracking().Include(a => a.Employee).AsQueryable();
        if (employeeId.HasValue) query = query.Where(a => a.EmployeeId == employeeId.Value);
        if (date.HasValue) query = query.Where(a => a.SchoolDate == date.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * limit)
            .Take(limit)
            .Select(a => new AttendanceListItem(
                a.Id, a.CreatedAt, a.Sequence, a.EmployeeId, a.CaptureId, a.DeviceId,
                a.CapturedAt, a.SchoolDate, a.Direction, a.Mode,
                a.TrafficLight, a.ScheduledExit, a.DeviationMinutes,
                new AttendanceListEmployee(a.Employee!.Id, a.Employee.Code, a.Employee.FullName)))
            .ToListAsync(ct);

        return new PagedResult<AttendanceListItem>(items, total, page, limit);
    }

    public async Task<SchoolConfig> GetSchoolAsync(CancellationToken ct = default)
        => await db.SchoolConfigs.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1, ct)
           ?? throw new NotFoundException("Configuración no encontrada");

    public async Task<SchoolConfig> UpdateSchoolAsync(string name, string timeZone, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // XLOCK evita que un marcaje tome la zona vieja mientras contamos el historial.
        var school = await db.SchoolConfigs
            .FromSqlRaw("SELECT id, name, timeZone FROM dbo.school_config WITH (XLOCK, ROWLOCK, HOLDLOCK) WHERE id = 1")
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Configuración no encontrada");

        if (school.TimeZone != timeZone && await db.Attendances.AnyAsync(ct))
        {
            throw new ConflictException("La zona horaria no puede cambiar después del primer marcaje");
        }

        school.Name = name.Trim();
        school.TimeZone = timeZone;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return school;
    }

    public async Task<IReadOnlyList<AdminUserView>> GetAdminsAsync(CancellationToken ct = default)
        => await db.AdminUsers.AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .Take(100)
            .Select(a => new AdminUserView(a.Id, a.CreatedAt, a.Email, a.Active, a.TokenVersion))
            .ToListAsync(ct);

    public async Task<AdminUserView> CreateAdminAsync(string email, string passwordHash, CancellationToken ct = default)
    {
        try
        {
            var user = new AdminUser
            {
                Id = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow,
                Email = email,
                PasswordHash = passwordHash,
                Active = true,
                TokenVersion = 0
            };
            db.AdminUsers.Add(user);
            await db.SaveChangesAsync(ct);
            return new AdminUserView(user.Id, user.CreatedAt, user.Email, user.Active, user.TokenVersion);
        }
        catch (Exception ex) when (SqlErrorHelper.IsDuplicateKey(ex))
        {
            throw new ConflictException("El código o correo ya existe");
        }
    }

    public async Task DeactivateAdminAsync(Guid id, CancellationToken ct = default)
    {
        var updated = await db.AdminUsers
            .Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Active, false)
                .SetProperty(a => a.TokenVersion, a => a.TokenVersion + 1), ct);
        if (updated == 0) throw new NotFoundException("Administrador no encontrado");
    }

    public async Task<SummarySnapshot> GetSummaryAsync(DateOnly date, CancellationToken ct = default)
    {
        var employees = await db.Employees.AsNoTracking().CountAsync(e => e.Active, ct);
        var enrolled = await db.Biometrics.AsNoTracking().CountAsync(ct);
        var marks = await db.Attendances.AsNoTracking().CountAsync(a => a.SchoolDate == date, ct);
        var presentToday = await db.Attendances.AsNoTracking()
            .Where(a => a.SchoolDate == date)
            .Select(a => a.EmployeeId)
            .Distinct()
            .CountAsync(ct);
        return new SummarySnapshot(employees, enrolled, marks, presentToday, date.ToString("yyyy-MM-dd"));
    }
}

public sealed class AttendanceRepository(SchoolAttendanceDbContext db) : IAttendanceRepository
{
    public async Task<MarkResult> RegisterMarkAsync(
        Guid employeeId,
        Guid captureId,
        string deviceId,
        DateTime capturedAtUtc,
        string mode,
        int minIntervalSeconds,
        DateTime serverNowUtc,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var sqlTx = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(tx);
            var conn = db.Database.GetDbConnection();

            // Bloquea school_config con HOLDLOCK antes de calcular la fecha escolar y semáforo en zona IANA.
            // Esto coordina estrictamente cualquier cambio de zona horaria concurrente.
            string timeZone;
            string? scheduledExit;
            await using (var cfgCmd = conn.CreateCommand())
            {
                cfgCmd.Transaction = sqlTx;
                cfgCmd.CommandText = "SELECT timeZone FROM dbo.school_config WITH (HOLDLOCK) WHERE id = 1";
                timeZone = (string)(await cfgCmd.ExecuteScalarAsync(ct))!;
            }

            await using (var empCmd = conn.CreateCommand())
            {
                empCmd.Transaction = sqlTx;
                empCmd.CommandText = "SELECT scheduledExit FROM dbo.employees WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE id = @EmployeeId";
                var p = empCmd.CreateParameter();
                p.ParameterName = "@EmployeeId";
                p.Value = employeeId;
                empCmd.Parameters.Add(p);
                var scalar = await empCmd.ExecuteScalarAsync(ct);
                scheduledExit = scalar is DBNull or null ? null : (string)scalar;
            }

            var schoolDate = AttendancePolicy.GetSchoolDate(serverNowUtc, timeZone);
            var classIn = SchedulePolicy.Classify(serverNowUtc, timeZone, "IN", scheduledExit);
            var classOut = SchedulePolicy.Classify(serverNowUtc, timeZone, "OUT", scheduledExit);

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = sqlTx;
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandText = "dbo.usp_Attendance_RegisterMark";

            AddParam(cmd, "@EmployeeId", employeeId, DbType.Guid);
            AddParam(cmd, "@CaptureId", captureId, DbType.Guid);
            AddParam(cmd, "@DeviceId", deviceId, DbType.String);
            AddParam(cmd, "@CapturedAt", capturedAtUtc, DbType.DateTime2);
            AddParam(cmd, "@Mode", mode, DbType.String);
            AddParam(cmd, "@MinIntervalSeconds", minIntervalSeconds, DbType.Int32);
            AddParam(cmd, "@SchoolDate", schoolDate.ToDateTime(TimeOnly.MinValue), DbType.Date);
            AddParam(cmd, "@TrafficLightIn", (object?)classIn.TrafficLight ?? DBNull.Value, DbType.String);
            AddParam(cmd, "@DeviationIn", (object?)classIn.DeviationMinutes ?? DBNull.Value, DbType.Int32);
            AddParam(cmd, "@TrafficLightOut", (object?)classOut.TrafficLight ?? DBNull.Value, DbType.String);
            AddParam(cmd, "@DeviationOut", (object?)classOut.DeviationMinutes ?? DBNull.Value, DbType.Int32);
            AddParam(cmd, "@ServerNowUtc", serverNowUtc, DbType.DateTime2);

            MarkResult result;
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await reader.ReadAsync(ct))
                {
                    throw new InvalidOperationException("El procedimiento de marcaje no devolvió resultados.");
                }

                result = new MarkResult(
                    Id: reader.GetGuid(reader.GetOrdinal("id")),
                    CreatedAt: DateTime.SpecifyKind(reader.GetDateTime(reader.GetOrdinal("createdAt")), DateTimeKind.Utc),
                    Sequence: reader.GetInt64(reader.GetOrdinal("sequence")),
                    EmployeeId: reader.GetGuid(reader.GetOrdinal("employeeId")),
                    CaptureId: reader.GetGuid(reader.GetOrdinal("captureId")),
                    DeviceId: reader.GetString(reader.GetOrdinal("deviceId")),
                    CapturedAt: DateTime.SpecifyKind(reader.GetDateTime(reader.GetOrdinal("capturedAt")), DateTimeKind.Utc),
                    SchoolDate: DateOnly.FromDateTime(reader.GetDateTime(reader.GetOrdinal("schoolDate"))),
                    Direction: reader.GetString(reader.GetOrdinal("direction")),
                    Mode: reader.GetString(reader.GetOrdinal("mode")),
                    TrafficLight: reader.IsDBNull(reader.GetOrdinal("trafficLight")) ? null : reader.GetString(reader.GetOrdinal("trafficLight")),
                    ScheduledExit: reader.IsDBNull(reader.GetOrdinal("scheduledExit")) ? null : reader.GetString(reader.GetOrdinal("scheduledExit")),
                    DeviationMinutes: reader.IsDBNull(reader.GetOrdinal("deviationMinutes")) ? null : reader.GetInt32(reader.GetOrdinal("deviationMinutes")),
                    EmployeeName: reader.GetString(reader.GetOrdinal("employeeName")),
                    Duplicate: reader.GetBoolean(reader.GetOrdinal("isDuplicate")));
            }

            await tx.CommitAsync(ct);
            return result;
        }
        catch (SqlException ex) when (ex.Number is 51010 or 51011)
        {
            await tx.RollbackAsync(ct);
            throw new ForbiddenException(ex.Message);
        }
        catch (SqlException ex) when (ex.Number is 51012 or 51013)
        {
            await tx.RollbackAsync(ct);
            throw new ConflictException(ex.Message);
        }
    }

    private static void AddParam(IDbCommand cmd, string name, object value, DbType type)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.DbType = type;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}

public sealed class BiometricRepository(SchoolAttendanceDbContext db) : IBiometricRepository
{
    public async Task<Guid> AuthorizeEnrollmentAsync(Guid employeeId, string tokenHash, DateTime nowUtc, CancellationToken ct = default)
    {
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (employee is null || !employee.Active || employee.ConsentSignedAt is null)
            throw new ForbiddenException("Consentimiento o empleado inválido");

        var ticket = await db.EnrollmentTickets.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash && t.EmployeeId == employeeId, ct);
        if (ticket is null || ticket.ExpiresAt < nowUtc)
            throw new UnauthorizedException("Ticket inválido o expirado");
        if (ticket.UsedAt is not null)
            throw new ConflictException("Ticket ya utilizado");

        var admin = await db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(a => a.Id == ticket.AdminId, ct);
        if (admin is null || !admin.Active || admin.TokenVersion != ticket.AdminVersion)
            throw new UnauthorizedException("Autorización administrativa revocada");

        return employeeId;
    }

    public async Task IssueTicketAsync(Guid employeeId, string tokenHash, Guid adminId, int adminVersion, DateTime expiresAtUtc, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var employee = await db.Employees
            .FromSqlInterpolated($"SELECT * FROM dbo.employees WITH (UPDLOCK, ROWLOCK) WHERE id = {employeeId}")
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Empleado no encontrado");

        if (!employee.Active || employee.ConsentSignedAt is null)
            throw new ForbiddenException("Se requiere empleado activo y consentimiento firmado");

        await db.EnrollmentTickets.Where(t => t.EmployeeId == employeeId).ExecuteDeleteAsync(ct);
        db.EnrollmentTickets.Add(new EnrollmentTicket
        {
            Id = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            EmployeeId = employeeId,
            TokenHash = tokenHash,
            AdminId = adminId,
            AdminVersion = adminVersion,
            ExpiresAt = expiresAtUtc,
            UsedAt = null
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<Guid> EnrollAsync(Guid employeeId, string tokenHash, string encryptedFmd, string format, string mode, DateTime nowUtc, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var employee = await db.Employees
            .FromSqlInterpolated($"SELECT * FROM dbo.employees WITH (UPDLOCK, ROWLOCK) WHERE id = {employeeId}")
            .FirstOrDefaultAsync(ct);
        if (employee is null || !employee.Active || employee.ConsentSignedAt is null)
            throw new ForbiddenException("Consentimiento o empleado inválido");

        var ticket = await db.EnrollmentTickets
            .FromSqlInterpolated($"SELECT * FROM dbo.enrollment_tickets WITH (UPDLOCK, ROWLOCK) WHERE tokenHash = {tokenHash} AND employeeId = {employeeId}")
            .FirstOrDefaultAsync(ct)
            ?? throw new UnauthorizedException("Ticket inválido");

        if (ticket.UsedAt is not null) throw new ConflictException("Ticket ya utilizado");
        if (ticket.ExpiresAt < nowUtc) throw new UnauthorizedException("Ticket expirado");

        var admin = await db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(a => a.Id == ticket.AdminId, ct);
        if (admin is null || !admin.Active || admin.TokenVersion != ticket.AdminVersion)
            throw new UnauthorizedException("Autorización administrativa revocada");

        var existing = await db.Biometrics.FirstOrDefaultAsync(b => b.EmployeeId == employeeId, ct);
        if (existing is null)
        {
            db.Biometrics.Add(new Biometric
            {
                Id = Guid.NewGuid(),
                CreatedAt = nowUtc,
                EmployeeId = employeeId,
                EncryptedFmd = encryptedFmd,
                Format = format,
                Mode = mode
            });
        }
        else
        {
            existing.EncryptedFmd = encryptedFmd;
            existing.Format = format;
            existing.Mode = mode;
        }

        ticket.UsedAt = nowUtc;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return employeeId;
    }

    public async Task<IReadOnlyList<(Guid EmployeeId, string EncryptedFmd, string Mode)>> GetActiveEncryptedTemplatesAsync(bool allowSimulation, CancellationToken ct = default)
    {
        var query = from b in db.Biometrics.AsNoTracking()
                    join e in db.Employees.AsNoTracking() on b.EmployeeId equals e.Id
                    where e.Active && e.ConsentSignedAt != null
                    select new { b.EmployeeId, b.EncryptedFmd, b.Mode };

        if (!allowSimulation)
        {
            query = query.Where(x => x.Mode != "simulation");
        }

        var rows = await query.ToListAsync(ct);
        return rows.Select(x => (x.EmployeeId, x.EncryptedFmd, x.Mode)).ToList();
    }
}

public sealed class ReportRepository(SchoolAttendanceDbContext db) : IReportRepository
{
    public async Task<IReadOnlyList<EmployeeAttendanceReportRow>> GetEmployeeSummaryReportAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandText = "dbo.usp_Reports_AttendanceSummaryByEmployee";

            var pFrom = cmd.CreateParameter(); pFrom.ParameterName = "@FromDate"; pFrom.DbType = DbType.Date; pFrom.Value = from.ToDateTime(TimeOnly.MinValue); cmd.Parameters.Add(pFrom);
            var pTo = cmd.CreateParameter(); pTo.ParameterName = "@ToDate"; pTo.DbType = DbType.Date; pTo.Value = to.ToDateTime(TimeOnly.MinValue); cmd.Parameters.Add(pTo);
            var pEmp = cmd.CreateParameter(); pEmp.ParameterName = "@EmployeeId"; pEmp.DbType = DbType.Guid; pEmp.Value = (object?)employeeId ?? DBNull.Value; cmd.Parameters.Add(pEmp);

            var rows = new List<EmployeeAttendanceReportRow>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(new EmployeeAttendanceReportRow(
                    EmployeeId: reader.GetGuid(reader.GetOrdinal("employeeId")),
                    Code: reader.GetString(reader.GetOrdinal("code")),
                    FullName: reader.GetString(reader.GetOrdinal("fullName")),
                    Position: reader.GetString(reader.GetOrdinal("position")),
                    ScheduledExit: reader.IsDBNull(reader.GetOrdinal("scheduledExit")) ? null : reader.GetString(reader.GetOrdinal("scheduledExit")),
                    TotalMarks: reader.GetInt32(reader.GetOrdinal("totalMarks")),
                    Entries: reader.GetInt32(reader.GetOrdinal("entries")),
                    Exits: reader.GetInt32(reader.GetOrdinal("exits")),
                    OnTimeCount: reader.GetInt32(reader.GetOrdinal("onTimeCount")),
                    LateCount: reader.GetInt32(reader.GetOrdinal("lateCount")),
                    VeryLateCount: reader.GetInt32(reader.GetOrdinal("veryLateCount")),
                    EarlyExitCount: reader.GetInt32(reader.GetOrdinal("earlyExitCount")),
                    TotalDeviationMinutes: reader.GetInt32(reader.GetOrdinal("totalDeviationMinutes")),
                    AverageDeviationMinutes: reader.GetDecimal(reader.GetOrdinal("averageDeviationMinutes"))));
            }
            return rows;
        }
        finally
        {
            if (shouldClose) await conn.CloseAsync();
        }
    }

    public async Task<IReadOnlyList<DailyPunctualityRow>> GetDailyPunctualityTrendAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandText = "dbo.usp_Reports_DailyPunctualityTrend";

            var pFrom = cmd.CreateParameter(); pFrom.ParameterName = "@FromDate"; pFrom.DbType = DbType.Date; pFrom.Value = from.ToDateTime(TimeOnly.MinValue); cmd.Parameters.Add(pFrom);
            var pTo = cmd.CreateParameter(); pTo.ParameterName = "@ToDate"; pTo.DbType = DbType.Date; pTo.Value = to.ToDateTime(TimeOnly.MinValue); cmd.Parameters.Add(pTo);

            var rows = new List<DailyPunctualityRow>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(new DailyPunctualityRow(
                    SchoolDate: DateOnly.FromDateTime(reader.GetDateTime(reader.GetOrdinal("schoolDate"))),
                    PresentEmployees: reader.GetInt32(reader.GetOrdinal("presentEmployees")),
                    TotalMarks: reader.GetInt32(reader.GetOrdinal("totalMarks")),
                    Entries: reader.GetInt32(reader.GetOrdinal("entries")),
                    Exits: reader.GetInt32(reader.GetOrdinal("exits")),
                    OnTimeCount: reader.GetInt32(reader.GetOrdinal("onTimeCount")),
                    LateCount: reader.GetInt32(reader.GetOrdinal("lateCount")),
                    VeryLateCount: reader.GetInt32(reader.GetOrdinal("veryLateCount")),
                    EarlyExitCount: reader.GetInt32(reader.GetOrdinal("earlyExitCount"))));
            }
            return rows;
        }
        finally
        {
            if (shouldClose) await conn.CloseAsync();
        }
    }
}

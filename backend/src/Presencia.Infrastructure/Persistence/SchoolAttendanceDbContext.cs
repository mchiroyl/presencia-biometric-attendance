using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Presencia.Domain.Entities;

namespace Presencia.Infrastructure.Persistence;

public sealed class PresenciaDbContext(DbContextOptions<PresenciaDbContext> options) : DbContext(options)
{
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<OrganizationConfig> OrganizationConfigs => Set<OrganizationConfig>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Biometric> Biometrics => Set<Biometric>();
    public DbSet<Attendance> Attendances => Set<Attendance>();
    public DbSet<EnrollmentTicket> EnrollmentTickets => Set<EnrollmentTicket>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUser>(e =>
        {
            e.ToTable("admin_users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("NEWID()");
            e.Property(x => x.CreatedAt).HasColumnName("createdAt").HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.PasswordHash).HasColumnName("passwordHash").HasMaxLength(256).IsRequired();
            e.Property(x => x.Active).HasColumnName("active").HasDefaultValue(true);
            e.Property(x => x.TokenVersion).HasColumnName("tokenVersion").HasDefaultValue(0);
        });

        modelBuilder.Entity<OrganizationConfig>(e =>
        {
            e.ToTable("organization_config");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
            e.Property(x => x.TimeZone).HasColumnName("timeZone").HasMaxLength(80).IsRequired();
        });

        modelBuilder.Entity<Employee>(e =>
        {
            // CRÍTICO EF Core 8: declara el trigger para evitar errores con cláusula OUTPUT en SQL Server.
            e.ToTable("employees", tb => tb.HasTrigger("TR_employees_code_immutable"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("NEWID()");
            e.Property(x => x.CreatedAt).HasColumnName("createdAt").HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.Code).HasColumnName("code").HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.FullName).HasColumnName("fullName").HasMaxLength(120).IsRequired();
            e.Property(x => x.Position).HasColumnName("position").HasMaxLength(100).HasDefaultValue("");
            e.Property(x => x.Active).HasColumnName("active").HasDefaultValue(true);
            e.Property(x => x.ConsentSignature).HasColumnName("consentSignature").HasMaxLength(200);
            e.Property(x => x.ConsentSignedAt).HasColumnName("consentSignedAt").HasColumnType("datetime2");
            e.Property(x => x.ConsentVersion).HasColumnName("consentVersion").HasMaxLength(20);
            e.Property(x => x.ScheduledExit).HasColumnName("scheduledExit").HasMaxLength(5);
            e.Property(x => x.HasPhoto).HasColumnName("hasPhoto").HasDefaultValue(false);
            e.Property(x => x.EncryptedPhoto).HasColumnName("encryptedPhoto").HasColumnType("nvarchar(max)");
        });

        modelBuilder.Entity<Biometric>(e =>
        {
            e.ToTable("biometrics");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("NEWID()");
            e.Property(x => x.CreatedAt).HasColumnName("createdAt").HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.EmployeeId).HasColumnName("employeeId").IsRequired();
            e.HasIndex(x => x.EmployeeId).IsUnique();
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.EncryptedFmd).HasColumnName("encryptedFmd").HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.Format).HasColumnName("format").HasMaxLength(40).IsRequired();
            e.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(16).IsRequired();
        });

        modelBuilder.Entity<Attendance>(e =>
        {
            e.ToTable("attendance");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("NEWID()");
            e.Property(x => x.CreatedAt).HasColumnName("createdAt").HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.Sequence).HasColumnName("sequence").ValueGeneratedOnAdd().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
            e.HasIndex(x => x.Sequence).IsUnique().HasDatabaseName("UX_attendance_sequence");
            e.Property(x => x.EmployeeId).HasColumnName("employeeId").IsRequired();
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            e.Property(x => x.CaptureId).HasColumnName("captureId").IsRequired();
            e.HasIndex(x => x.CaptureId).IsUnique();
            e.Property(x => x.DeviceId).HasColumnName("deviceId").HasMaxLength(64).IsRequired();
            e.Property(x => x.CapturedAt).HasColumnName("capturedAt").HasColumnType("datetime2").IsRequired();
            e.Property(x => x.WorkDate).HasColumnName("WorkDate").HasColumnType("date").IsRequired();
            e.Property(x => x.Direction).HasColumnName("direction").HasMaxLength(3).IsRequired();
            e.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(16).IsRequired();
            e.Property(x => x.TrafficLight).HasColumnName("trafficLight").HasMaxLength(16);
            e.Property(x => x.ScheduledExit).HasColumnName("scheduledExit").HasMaxLength(5);
            e.Property(x => x.DeviationMinutes).HasColumnName("deviationMinutes");
            e.HasIndex(x => new { x.EmployeeId, x.WorkDate, x.CreatedAt }).HasDatabaseName("IX_attendance_employee_workdate");
        });

        modelBuilder.Entity<EnrollmentTicket>(e =>
        {
            e.ToTable("enrollment_tickets");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("NEWID()");
            e.Property(x => x.CreatedAt).HasColumnName("createdAt").HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.EmployeeId).HasColumnName("employeeId").IsRequired();
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TokenHash).HasColumnName("tokenHash").HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.AdminId).HasColumnName("adminId").IsRequired();
            e.HasOne(x => x.Admin).WithMany().HasForeignKey(x => x.AdminId).OnDelete(DeleteBehavior.NoAction);
            e.Property(x => x.AdminVersion).HasColumnName("adminVersion").IsRequired();
            e.Property(x => x.ExpiresAt).HasColumnName("expiresAt").HasColumnType("datetime2").IsRequired();
            e.Property(x => x.UsedAt).HasColumnName("usedAt").HasColumnType("datetime2");
        });
    }
}

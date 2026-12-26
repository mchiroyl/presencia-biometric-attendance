using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SchoolAttendance.Infrastructure.Persistence;

public sealed class SchoolAttendanceDbContextFactory : IDesignTimeDbContextFactory<SchoolAttendanceDbContext>
{
    public SchoolAttendanceDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SchoolAttendanceDbContext>()
            .UseSqlServer("Server=127.0.0.1,1433;Database=SchoolAttendance;User Id=sa;Password=DesignTimeOnly!;Encrypt=True;TrustServerCertificate=True;")
            .Options;
        return new SchoolAttendanceDbContext(options);
    }
}

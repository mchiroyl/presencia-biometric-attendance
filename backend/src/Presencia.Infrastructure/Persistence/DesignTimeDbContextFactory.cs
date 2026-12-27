using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Presencia.Infrastructure.Persistence;

public sealed class PresenciaDbContextFactory : IDesignTimeDbContextFactory<PresenciaDbContext>
{
    public PresenciaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PresenciaDbContext>()
            .UseSqlServer("Server=127.0.0.1,1433;Database=Presencia;User Id=sa;Password=DesignTimeOnly!;Encrypt=True;TrustServerCertificate=True;")
            .Options;
        return new PresenciaDbContext(options);
    }
}

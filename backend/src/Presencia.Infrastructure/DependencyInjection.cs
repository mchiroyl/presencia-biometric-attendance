using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Presencia.Application.Ports;
using Presencia.Domain.Interfaces;
using Presencia.Infrastructure.Configuration;
using Presencia.Infrastructure.Persistence;
using Presencia.Infrastructure.Persistence.Repositories;
using Presencia.Infrastructure.Security;

namespace Presencia.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, AppConfiguration config)
    {
        services.AddSingleton(config);
        services.AddSingleton(config.ToRuntimeSettings());

        services.AddSingleton<IPasswordHasher, ScryptPasswordHasher>();
        services.AddSingleton<ICryptoService>(_ => new AesGcmCryptoService(config.BiometricEncryptionKey, config.DeviceSigningKey));
        services.AddSingleton<IJwtTokenService>(_ => new JwtTokenService(config.JwtSecret));
        services.AddSingleton<IPhotoNormalizer, SkiaPhotoNormalizer>();

        services.AddDbContext<PresenciaDbContext>(options =>
            options.UseSqlServer(config.BuildConnectionString()));

        services.AddScoped<IHealthRepository, HealthRepository>();
        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<IAdminRepository, AdminRepository>();
        services.AddScoped<IAttendanceRepository, AttendanceRepository>();
        services.AddScoped<IBiometricRepository, BiometricRepository>();
        services.AddScoped<IReportRepository, ReportRepository>();

        return services;
    }
}

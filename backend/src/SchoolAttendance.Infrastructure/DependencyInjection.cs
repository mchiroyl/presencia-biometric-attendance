using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Domain.Interfaces;
using SchoolAttendance.Infrastructure.Configuration;
using SchoolAttendance.Infrastructure.Persistence;
using SchoolAttendance.Infrastructure.Persistence.Repositories;
using SchoolAttendance.Infrastructure.Security;

namespace SchoolAttendance.Infrastructure;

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

        services.AddDbContext<SchoolAttendanceDbContext>(options =>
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

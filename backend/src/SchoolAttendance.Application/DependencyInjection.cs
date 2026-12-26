using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Application.Services;

namespace SchoolAttendance.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.AddScoped<AuthService>();
        services.AddScoped<AdminService>();
        services.AddScoped<AttendanceService>();
        services.AddScoped<BiometricService>();
        services.AddScoped<ReportService>();

        return services;
    }
}

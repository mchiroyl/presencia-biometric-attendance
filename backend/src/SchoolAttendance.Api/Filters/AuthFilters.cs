using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Domain.Exceptions;
using SchoolAttendance.Domain.Interfaces;

namespace SchoolAttendance.Api.Filters;

public sealed record AdminPrincipal(Guid Id, string Email, int TokenVersion);

public static class HttpContextExtensions
{
    private const string AdminKey = "AdminPrincipal";

    public static void SetAdmin(this HttpContext context, AdminPrincipal admin) => context.Items[AdminKey] = admin;

    public static AdminPrincipal GetAdmin(this HttpContext context)
        => context.Items[AdminKey] as AdminPrincipal ?? throw new UnauthorizedException("Inicie sesión");
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AdminOnlyAttribute : ServiceFilterAttribute
{
    public AdminOnlyAttribute() : base(typeof(AdminAuthFilter)) { }
}

public sealed class AdminAuthFilter(IJwtTokenService jwt, IAuthRepository users) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var header = context.HttpContext.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            throw new UnauthorizedException("Inicie sesión");
        }

        var token = header["Bearer ".Length..].Trim();
        var claims = jwt.ValidateAdminToken(token);
        var user = await users.FindByIdAsync(claims.AdminId, context.HttpContext.RequestAborted);
        if (user is null || !user.Active || user.TokenVersion != claims.TokenVersion)
        {
            throw new UnauthorizedException("Sesión inválida o expirada");
        }

        context.HttpContext.SetAdmin(new AdminPrincipal(user.Id, user.Email, user.TokenVersion));
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class DeviceOnlyAttribute : ServiceFilterAttribute
{
    public DeviceOnlyAttribute() : base(typeof(DeviceAuthFilter)) { }
}

public sealed class DeviceAuthFilter(RuntimeSettings settings, ICryptoService crypto) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var headers = context.HttpContext.Request.Headers;
        var token = headers["X-Device-Token"].ToString();
        if (string.IsNullOrEmpty(token) || !crypto.ConstantTimeEquals(token, settings.DeviceToken))
        {
            throw new UnauthorizedException("Dispositivo no autorizado");
        }

        // Este contrato se usa desde HttpClient del puente, nunca desde scripts de navegador.
        if (headers.ContainsKey("Origin"))
        {
            throw new UnauthorizedException("Ruta exclusiva del puente");
        }
    }
}

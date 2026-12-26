using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Domain.Exceptions;

namespace SchoolAttendance.Infrastructure.Security;

public sealed class JwtTokenService(string jwtSecret) : IJwtTokenService
{
    private const string EnrollmentAudience = "device-enrollment";
    private readonly SymmetricSecurityKey _key = new(Encoding.UTF8.GetBytes(jwtSecret));
    private readonly JwtSecurityTokenHandler _handler = new() { MapInboundClaims = false };

    public string IssueAdminToken(Guid adminId, int tokenVersion, TimeSpan lifetime)
    {
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", adminId.ToString()),
                new Claim("role", "admin"),
                new Claim("version", tokenVersion.ToString(), ClaimValueTypes.Integer32)
            ]),
            NotBefore = now,
            Expires = now.Add(lifetime),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
        };

        return _handler.WriteToken(_handler.CreateToken(descriptor));
    }

    public AdminTokenClaims ValidateAdminToken(string token)
    {
        try
        {
            var principal = _handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = _key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            }, out _);

            var role = principal.FindFirst("role")?.Value;
            var sub = principal.FindFirst("sub")?.Value;
            var versionRaw = principal.FindFirst("version")?.Value;

            if (role != "admin" || !Guid.TryParse(sub, out var adminId) || !int.TryParse(versionRaw, out var version))
            {
                throw new UnauthorizedException("Sesión inválida o expirada");
            }

            return new AdminTokenClaims(adminId, version);
        }
        catch (AppException)
        {
            throw;
        }
        catch
        {
            throw new UnauthorizedException("Sesión inválida o expirada");
        }
    }

    public string IssueEnrollmentTicket(Guid employeeId, TimeSpan lifetime)
    {
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", employeeId.ToString()),
                new Claim("purpose", "enroll"),
                new Claim("jti", Guid.NewGuid().ToString())
            ]),
            Audience = EnrollmentAudience,
            NotBefore = now,
            Expires = now.Add(lifetime),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
        };

        return _handler.WriteToken(_handler.CreateToken(descriptor));
    }

    public Guid ValidateEnrollmentTicket(string ticket)
    {
        try
        {
            var principal = _handler.ValidateToken(ticket, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = _key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuer = false,
                ValidateAudience = true,
                ValidAudience = EnrollmentAudience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            }, out _);

            var purpose = principal.FindFirst("purpose")?.Value;
            var sub = principal.FindFirst("sub")?.Value;
            if (purpose != "enroll" || !Guid.TryParse(sub, out var employeeId))
            {
                throw new UnauthorizedException("Ticket inválido o expirado");
            }

            return employeeId;
        }
        catch (AppException)
        {
            throw;
        }
        catch
        {
            throw new UnauthorizedException("Ticket inválido o expirado");
        }
    }
}

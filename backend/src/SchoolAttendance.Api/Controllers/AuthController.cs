using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolAttendance.Api.Filters;
using SchoolAttendance.Application.DTOs;
using SchoolAttendance.Application.Services;

namespace SchoolAttendance.Api.Controllers;

[ApiController]
[Route("auth")]
public sealed class AuthController(AuthService service) : ControllerBase
{
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
        => Ok(await service.LoginAsync(request, ct));

    [HttpGet("me")]
    [AdminOnly]
    public ActionResult<MeResponse> Me()
        => Ok(new MeResponse(HttpContext.GetAdmin().Email));

    [HttpPost("password")]
    [AdminOnly]
    public async Task<ActionResult<MessageResponse>> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
        => Ok(await service.ChangePasswordAsync(HttpContext.GetAdmin().Id, request, ct));
}

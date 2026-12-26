using Microsoft.AspNetCore.Mvc;
using SchoolAttendance.Application.DTOs;
using SchoolAttendance.Application.Ports;
using SchoolAttendance.Domain.Exceptions;
using SchoolAttendance.Domain.Interfaces;

namespace SchoolAttendance.Api.Controllers;

[ApiController]
public sealed class HealthController(IHealthRepository healthRepo, IAdminRepository adminRepo, RuntimeSettings settings) : ControllerBase
{
    [HttpGet("health")]
    public async Task<ActionResult<HealthResponse>> Health(CancellationToken ct)
    {
        if (!await healthRepo.CanConnectAsync(ct))
        {
            throw new ServiceUnavailableException("Base de datos no disponible");
        }

        return Ok(new HealthResponse("ok", "connected", settings.AllowSimulation));
    }

    [HttpGet("school")]
    public async Task<ActionResult<Domain.Entities.SchoolConfig>> School(CancellationToken ct)
        => Ok(await adminRepo.GetSchoolAsync(ct));
}

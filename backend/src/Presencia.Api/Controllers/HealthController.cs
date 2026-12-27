using Microsoft.AspNetCore.Mvc;
using Presencia.Application.DTOs;
using Presencia.Application.Ports;
using Presencia.Domain.Exceptions;
using Presencia.Domain.Interfaces;

namespace Presencia.Api.Controllers;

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

    [HttpGet("organization")]
    public async Task<ActionResult<Domain.Entities.OrganizationConfig>> Organization(CancellationToken ct)
        => Ok(await adminRepo.GetOrganizationAsync(ct));
}

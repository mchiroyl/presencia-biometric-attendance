using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Presencia.Api.Filters;
using Presencia.Application.DTOs;
using Presencia.Application.Services;
using Presencia.Domain.Exceptions;

namespace Presencia.Api.Controllers;

[ApiController]
[Route("admin")]
[AdminOnly]
public sealed class AdminController(AdminService service, BiometricService biometric) : ControllerBase
{
    private static readonly HashSet<string> AllowedPatchFields =
        new(["photoDataUrl", "scheduledExit", "fullName", "position", "active", "consentSignature"], StringComparer.Ordinal);

    [HttpGet("employees")]
    public async Task<IActionResult> GetEmployees([FromQuery] int page = 1, [FromQuery] int limit = 25, [FromQuery] string? search = null, CancellationToken ct = default)
        => Ok(await service.GetEmployeesAsync(page, limit, search, ct));

    [HttpGet("employees/{id:guid}/photo")]
    public async Task<IActionResult> GetPhoto(Guid id, CancellationToken ct)
        => Ok(await service.GetPhotoAsync(id, ct));

    [HttpPost("employees")]
    public async Task<IActionResult> CreateEmployee([FromBody] CreateEmployeeRequest request, CancellationToken ct)
    {
        var created = await service.CreateEmployeeAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("employees/{id:guid}")]
    public async Task<IActionResult> UpdateEmployee(Guid id, [FromBody] JsonObject body, CancellationToken ct)
    {
        if (body is null) throw new BadRequestException("Cuerpo de solicitud inválido.");

        foreach (var kv in body)
        {
            if (!AllowedPatchFields.Contains(kv.Key))
            {
                throw new BadRequestException($"Campo no permitido: {kv.Key}");
            }
        }

        string? ReadStringOrNull(string key, out bool present)
        {
            present = body.TryGetPropertyValue(key, out var node);
            if (!present || node is null) return null;
            if (node is not JsonValue val || !val.TryGetValue<string>(out var str))
            {
                throw new BadRequestException($"El campo {key} debe ser texto.");
            }
            return str;
        }

        bool hasActive = body.TryGetPropertyValue("active", out var activeNode);
        bool activeVal = false;
        if (hasActive)
        {
            if (activeNode is null) throw new BadRequestException("Campo requerido no admite null");
            if (activeNode is not JsonValue av || !av.TryGetValue<bool>(out activeVal))
            {
                throw new BadRequestException("El campo active debe ser booleano.");
            }
        }

        var fullName = ReadStringOrNull("fullName", out var hasFullName);
        var position = ReadStringOrNull("position", out var hasPosition);
        var scheduledExit = ReadStringOrNull("scheduledExit", out var hasScheduledExit);
        var consentSignature = ReadStringOrNull("consentSignature", out var hasConsentSignature);
        var photoDataUrl = ReadStringOrNull("photoDataUrl", out var hasPhotoDataUrl);

        var command = new UpdateEmployeeCommand(
            hasFullName, fullName,
            hasPosition, position,
            hasScheduledExit, scheduledExit,
            hasActive, activeVal,
            hasConsentSignature, consentSignature,
            hasPhotoDataUrl, photoDataUrl);

        return Ok(await service.UpdateEmployeeAsync(id, command, ct));
    }

    [HttpDelete("employees/{id:guid}")]
    public async Task<IActionResult> DeactivateEmployee(Guid id, CancellationToken ct)
        => Ok(await service.DeactivateEmployeeAsync(id, ct));

    [HttpPost("employees/{id:guid}/enrollment-ticket")]
    public async Task<IActionResult> IssueTicket(Guid id, CancellationToken ct)
    {
        var admin = HttpContext.GetAdmin();
        var ticket = await biometric.IssueTicketAsync(id, admin.Id, admin.TokenVersion, ct);
        return StatusCode(StatusCodes.Status201Created, ticket);
    }

    [HttpGet("attendance")]
    public async Task<IActionResult> GetAttendance(
        [FromQuery] int page = 1,
        [FromQuery] int limit = 25,
        [FromQuery] Guid? employeeId = null,
        [FromQuery] string? date = null,
        CancellationToken ct = default)
        => Ok(await service.GetAttendanceAsync(page, limit, employeeId, date, ct));

    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(CancellationToken ct)
        => Ok(await service.GetSummaryAsync(ct));

    [HttpGet("organization")]
    public async Task<IActionResult> GetOrganization(CancellationToken ct)
        => Ok(await service.GetOrganizationAsync(ct));

    [HttpPatch("organization")]
    public async Task<IActionResult> UpdateOrganization([FromBody] UpdateOrganizationRequest request, CancellationToken ct)
        => Ok(await service.UpdateOrganizationAsync(request, ct));

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(CancellationToken ct)
        => Ok(await service.GetAdminsAsync(ct));

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateAdminRequest request, CancellationToken ct)
    {
        var created = await service.CreateAdminAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpDelete("users/{id:guid}")]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken ct)
    {
        await service.DeactivateAdminAsync(id, HttpContext.GetAdmin().Id, ct);
        return Ok(new MessageResponse("Administrador desactivado"));
    }
}

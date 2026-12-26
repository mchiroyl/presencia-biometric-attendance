using Microsoft.AspNetCore.Mvc;
using SchoolAttendance.Api.Filters;
using SchoolAttendance.Application.DTOs;
using SchoolAttendance.Application.Services;

namespace SchoolAttendance.Api.Controllers;

[ApiController]
[Route("attendance")]
public sealed class AttendanceController(AttendanceService service) : ControllerBase
{
    [HttpPost("mark")]
    public async Task<IActionResult> Mark([FromBody] MarkAttendanceRequest request, CancellationToken ct)
    {
        var result = await service.MarkAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}

[ApiController]
[Route("device")]
[DeviceOnly]
public sealed class DeviceController(BiometricService service) : ControllerBase
{
    [HttpGet("templates")]
    public async Task<IActionResult> Templates(CancellationToken ct)
        => Ok(await service.GetTemplatesAsync(ct));

    [HttpPost("enrollments/authorize")]
    public async Task<IActionResult> Authorize([FromBody] EnrollmentAuthorizationRequest request, CancellationToken ct)
        => Ok(await service.AuthorizeAsync(request, ct));

    [HttpPost("enrollments")]
    public async Task<IActionResult> Enroll([FromBody] EnrollmentRequest request, CancellationToken ct)
    {
        var result = await service.EnrollAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}

[ApiController]
[Route("admin/reports")]
[AdminOnly]
public sealed class ReportsController(ReportService service) : ControllerBase
{
    [HttpGet("employees")]
    public async Task<ActionResult<EmployeeReportResponse>> EmployeeSummary(
        [FromQuery] string? from = null,
        [FromQuery] string? to = null,
        [FromQuery] Guid? employeeId = null,
        CancellationToken ct = default)
        => Ok(await service.GetEmployeeSummaryAsync(from, to, employeeId, ct));

    [HttpGet("daily")]
    public async Task<ActionResult<DailyReportResponse>> DailyTrend(
        [FromQuery] string? from = null,
        [FromQuery] string? to = null,
        CancellationToken ct = default)
        => Ok(await service.GetDailyTrendAsync(from, to, ct));
}

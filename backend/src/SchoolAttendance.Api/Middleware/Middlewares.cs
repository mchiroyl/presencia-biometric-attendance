using System.Text.Json;
using Microsoft.Data.SqlClient;
using SchoolAttendance.Domain.Exceptions;

namespace SchoolAttendance.Api.Middleware;

public sealed class GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (AppException ex)
        {
            await WriteErrorAsync(context, ex.StatusCode, ex.Message);
        }
        catch (JsonException)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "Cuerpo JSON inválido o contiene campos no permitidos.");
        }
        catch (BadHttpRequestException ex)
        {
            await WriteErrorAsync(context, ex.StatusCode, ex.StatusCode == 413 ? "La solicitud excede el límite de 3 MB." : "Solicitud inválida.");
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            await WriteErrorAsync(context, StatusCodes.Status409Conflict, "El código o correo ya existe");
        }
        catch (Exception ex)
        {
            logger.LogError("Fallo interno de aplicación ({ExceptionType})", ex.GetType().Name);
            await WriteErrorAsync(context, StatusCodes.Status500InternalServerError, "Error interno. Intente de nuevo.");
        }
    }

    private static Task WriteErrorAsync(HttpContext context, int statusCode, string message)
    {
        if (context.Response.HasStarted) return Task.CompletedTask;
        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        var payload = new
        {
            statusCode,
            message,
            traceId = context.TraceIdentifier
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
    }
}

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-XSS-Protection"] = "0";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-site";
        headers["Cache-Control"] = "no-store";
        return next(context);
    }
}

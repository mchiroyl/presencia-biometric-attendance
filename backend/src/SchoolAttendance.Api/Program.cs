using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi.Models;
using SchoolAttendance.Api.Filters;
using SchoolAttendance.Api.Middleware;
using SchoolAttendance.Application;
using SchoolAttendance.Infrastructure;
using SchoolAttendance.Infrastructure.Configuration;
using SchoolAttendance.Infrastructure.Persistence;

if (args.Contains("--init-db"))
{
    try
    {
        await DatabaseInitializer.InitializeAsync();
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Inicialización fallida ({ex.GetType().Name}). Revise Docker, credenciales y configuración; no se imprimen secretos.");
        return 1;
    }
}

if (args.Contains("--healthcheck"))
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        var response = await client.GetAsync("http://127.0.0.1:3000/health");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        return 1;
    }
}

var runtimeConfig = AppConfiguration.LoadRuntime();
var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls($"http://127.0.0.1:{runtimeConfig.Port}");
}

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 3 * 1024 * 1024;
});

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(runtimeConfig);

builder.Services.AddScoped<AdminAuthFilter>();
builder.Services.AddScoped<DeviceAuthFilter>();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Dato inválido o campo no permitido." : e.ErrorMessage)
                .Distinct()
                .ToArray();
            return new BadRequestObjectResult(new
            {
                statusCode = 400,
                message = errors.Length > 0 ? string.Join(" ", errors) : "Solicitud inválida."
            });
        };
    });

builder.Services.AddCors(options =>
{
    options.AddPolicy("LocalFrontend", policy =>
    {
        policy.WithOrigins(runtimeConfig.AllowedOrigins)
              .WithMethods("GET", "POST", "PATCH", "DELETE")
              .WithHeaders("Content-Type", "Authorization")
              .DisallowCredentials();
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await ctx.HttpContext.Response.WriteAsync(
            """{"statusCode":429,"message":"Demasiadas solicitudes. Intente de nuevo en un momento."}""", ct);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "local",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "local",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Environment.IsEnvironment("Testing") ? 60 : 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Presencia — API de Control de Asistencia Biométrico Escolar",
        Version = "v1",
        Description = "Backend ASP.NET Core 8 con Clean Architecture, EF Core 8, Inyección de Dependencias y Stored Procedures en SQL Server."
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Token JWT emitido por POST /auth/login"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            []
        }
    });
});

var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseCors("LocalFrontend");
app.UseRateLimiter();

if (app.Environment.IsDevelopment() || string.Equals(Environment.GetEnvironmentVariable("ENABLE_SWAGGER"), "true", StringComparison.OrdinalIgnoreCase))
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Presencia API v1");
    });
}

app.MapControllers();

await app.RunAsync();
return 0;

public partial class Program { }

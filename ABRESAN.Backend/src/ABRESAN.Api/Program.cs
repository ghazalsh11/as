using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using ABRESAN.Api.Middleware;
using ABRESAN.Api.Security;
using ABRESAN.Application;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.Common.Options;
using ABRESAN.Domain.Contracts;
using ABRESAN.Infrastructure;
using ABRESAN.Infrastructure.Persistence;
using ABRESAN.Infrastructure.Persistence.Seed;
using ABRESAN.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Enable execution as a native Windows Service when deployed on the factory Windows Server.
builder.Host.UseWindowsService(options =>
{
    options.ServiceName = "ABRESAN.FactoryBackend";
});

// Host-scoped structured logging via Serilog (avoids static logger collisions across parallel test hosts
// and strictly excludes Authorization headers, tokens, and passwords).
builder.Host.UseSerilog((context, _, loggerConfig) =>
{
    loggerConfig
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console(outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}Z {Level:u3}] [{RequestId}] {Message:lj}{NewLine}{Exception}");
});

// Enforce request body size limits against oversized payload attacks.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1_048_576; // 1 MB
    kestrel.Limits.MaxRequestHeadersTotalSize = 16_384;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, HttpCurrentUserService>();

builder.Services.AddAbresanApplication();
builder.Services.AddAbresanInfrastructure(builder.Configuration);

// JWT Bearer Authentication with live SecurityStamp and Active status check
var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtOptions = jwtSection.Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey) || jwtOptions.SigningKey.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be configured via environment variables or secret store (minimum 32 characters).");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = JwtRegisteredClaimNames.UniqueName,
            RoleClaimType = ClaimTypes.Role
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var sub = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
                var stamp = context.Principal?.FindFirstValue(JwtTokenService.SecurityStampClaimType);

                if (!Guid.TryParse(sub, out var userId) || string.IsNullOrWhiteSpace(stamp))
                {
                    context.Fail("Missing required identity claims.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AbresanDbContext>();
                var userState = await db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.SecurityStamp })
                    .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                if (userState is null || !userState.IsActive || !string.Equals(userState.SecurityStamp, stamp, StringComparison.Ordinal))
                {
                    context.Fail("Session has been invalidated or user is inactive.");
                }
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

// Strict configurable CORS (never wildcard '*' on authenticated endpoints)
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("ConfiguredClients", policy =>
    {
        if (corsOrigins.Length > 0)
        {
            policy.WithOrigins(corsOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});

// Proxy-aware rate limiting against brute-force login & registration abuse.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth-strict", httpContext =>
    {
        var networkPolicy = httpContext.RequestServices.GetRequiredService<INetworkAccessPolicy>();
        var forwardedFor = httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        var evaluation = networkPolicy.Evaluate(httpContext.Connection.RemoteIpAddress, forwardedFor);
        var partitionKey = evaluation.ResolvedClientIp?.ToString()
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";

        var securityOptions = httpContext.RequestServices
            .GetRequiredService<IOptions<AuthSecurityOptions>>().Value;
        var permitLimit = Math.Clamp(securityOptions.AuthRateLimitPerMinute, 5, 500);

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: partitionKey,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
    });
});

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var problem = new ValidationProblemDetails(context.ModelState)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "validation.model_state_invalid",
                Detail = "ساختار درخواست ارسال‌شده معتبر نیست.",
                Instance = context.HttpContext.Request.Path.Value
            };
            problem.Extensions["requestId"] = context.HttpContext.TraceIdentifier;
            return new BadRequestObjectResult(problem);
        };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ABRESAN Factory Management Backend API",
        Version = "v1",
        Description = "زیرساخت مرکزی Backend سامانه مدیریت کارخانه گروه آبرسان (اپلیکیشن کارکنان و اپلیکیشن مدیران)"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "توکن Access JWT را وارد کنید."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });

    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

var app = builder.Build();

// Apply EF Core migrations only when explicitly enabled (Development/Test);
// seed static system Roles & Permissions strictly AFTER all migrations are applied.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
    var startupLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ABRESAN.Startup");
    var autoMigrate = app.Configuration.GetValue<bool>("Database:AutoMigrateOnStartup");

    var canConnect = await db.Database.CanConnectAsync();
    if (!canConnect)
    {
        startupLogger.LogWarning(
            "PostgreSQL database is unreachable at startup; skipping migrations and reference data seeding.");
    }
    else
    {
        if (autoMigrate)
        {
            startupLogger.LogInformation(
                "Database:AutoMigrateOnStartup is enabled. Applying pending EF Core migrations...");
            await db.Database.MigrateAsync();
        }

        var appliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        var pendingMigrations = (await db.Database.GetPendingMigrationsAsync()).ToList();

        // Seed ONLY static Roles and Permissions (never fake users/employees/attendance),
        // and NEVER run Seeder before all EF Core migrations have been applied.
        if (appliedMigrations.Count > 0 && pendingMigrations.Count == 0)
        {
            var seeder = scope.ServiceProvider.GetRequiredService<SystemReferenceDataSeeder>();
            await seeder.SeedAsync();
        }
        else
        {
            startupLogger.LogWarning(
                "Skipping SystemReferenceDataSeeder because database schema is not fully migrated (Applied={AppliedCount}, Pending={PendingCount}). Apply EF Core migrations first.",
                appliedMigrations.Count,
                pendingMigrations.Count);
        }
    }
}

app.UseExceptionHandler();
app.UseMiddleware<RequestCorrelationMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "ABRESAN Backend API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("ConfiguredClients");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<IdempotencyMiddleware>();

app.MapGet("/health/live", () => Results.Ok(new { status = "Live", utcNow = DateTimeOffset.UtcNow }))
    .AllowAnonymous();

app.MapGet("/health/ready", async (AbresanDbContext db, CancellationToken ct) =>
{
    var ok = await db.Database.CanConnectAsync(ct);
    return ok
        ? Results.Ok(new { status = "Ready", database = "Connected", utcNow = DateTimeOffset.UtcNow })
        : Results.Problem("Database is unreachable.", statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapControllers();

await app.RunAsync();

public partial class Program;

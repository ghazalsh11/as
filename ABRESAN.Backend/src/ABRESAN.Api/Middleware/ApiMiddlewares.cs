using System.Security.Cryptography;
using System.Text;
using ABRESAN.Domain.Contracts;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Serilog.Context;

namespace ABRESAN.Api.Middleware;

public sealed class RequestCorrelationMiddleware
{
    private const string CorrelationHeader = "X-Correlation-Id";
    private const string RequestIdHeader = "X-Request-Id";
    private readonly RequestDelegate _next;

    public RequestCorrelationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var incomingCorrelation = context.Request.Headers[CorrelationHeader].FirstOrDefault();
        var correlationId = !string.IsNullOrWhiteSpace(incomingCorrelation) && incomingCorrelation.Length <= 64
            ? incomingCorrelation
            : Guid.NewGuid().ToString("N");

        context.Items[CorrelationHeader] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[RequestIdHeader] = context.TraceIdentifier;
            context.Response.Headers[CorrelationHeader] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("RequestId", context.TraceIdentifier))
        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await _next(context);
        }
    }
}

public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Permitted-Cross-Domain-Policies"] = "none";
            if (context.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase))
            {
                headers["Cache-Control"] = "no-store";
                headers["Pragma"] = "no-cache";
            }

            return Task.CompletedTask;
        });

        await _next(context);
    }
}

/// <summary>
/// Supports optional Idempotency-Key header on state-changing POST/PUT endpoints so mobile clients
/// retrying over unstable factory Wi-Fi do not create duplicate records.
/// </summary>
public sealed class IdempotencyMiddleware
{
    private const string HeaderName = "Idempotency-Key";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);
    private readonly RequestDelegate _next;

    public IdempotencyMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IIdempotencyStore store)
    {
        if (!HttpMethods.IsPost(context.Request.Method) && !HttpMethods.IsPut(context.Request.Method))
        {
            await _next(context);
            return;
        }

        // Security guard: never persist responses containing JWTs, Refresh Tokens, or credentials.
        if (context.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var key = context.Request.Headers[HeaderName].FirstOrDefault()?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            await _next(context);
            return;
        }

        if (key.Length > 128)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid Idempotency-Key",
                Detail = "Idempotency-Key must not exceed 128 characters."
            });
            return;
        }

        var path = context.Request.Path.Value ?? "/";
        context.Request.EnableBuffering();
        string bodyText;
        using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true))
        {
            bodyText = await reader.ReadToEndAsync();
            context.Request.Body.Position = 0;
        }

        var requestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{context.Request.Method}:{path}:{bodyText}")));

        var existing = await store.GetAsync(key, path, context.RequestAborted);
        if (existing is not null)
        {
            if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                await context.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Idempotency-Key Conflict",
                    Detail = "این Idempotency-Key قبلاً با بدنه درخواست متفاوت استفاده شده است."
                });
                return;
            }

            context.Response.StatusCode = existing.ResponseStatusCode;
            context.Response.Headers["X-Idempotent-Replayed"] = "true";
            if (existing.ResponseStatusCode != StatusCodes.Status204NoContent &&
                !string.IsNullOrEmpty(existing.ResponseBodyJson))
            {
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(existing.ResponseBodyJson, context.RequestAborted);
            }

            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await _next(context);

            buffer.Position = 0;
            var responseText = await new StreamReader(buffer, Encoding.UTF8, leaveOpen: true).ReadToEndAsync();

            if (context.Response.StatusCode is >= 200 and < 300)
            {
                await store.SaveAsync(
                    new IdempotencySnapshot(key, path, requestHash, context.Response.StatusCode, responseText),
                    DefaultTtl,
                    context.RequestAborted);
            }

            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted);
        }
        finally
        {
            context.Response.Body = originalBody;
        }
    }
}

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;
    private readonly IHostEnvironment _environment;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IHostEnvironment environment)
    {
        _logger = logger;
        _environment = environment;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Unhandled exception on {Method} {Path} (RequestId={RequestId})",
            httpContext.Request.Method,
            httpContext.Request.Path.Value,
            httpContext.TraceIdentifier);

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "خطای داخلی سرور",
            Detail = _environment.IsDevelopment()
                ? exception.Message
                : "در پردازش درخواست خطای غیرمنتظره‌ای رخ داد. لطفاً شناسه درخواست را به تیم پشتیبانی گزارش دهید.",
            Instance = httpContext.Request.Path.Value
        };

        problem.Extensions["requestId"] = httpContext.TraceIdentifier;
        if (httpContext.Items.TryGetValue("X-Correlation-Id", out var correlationId))
        {
            problem.Extensions["correlationId"] = correlationId;
        }

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }
}

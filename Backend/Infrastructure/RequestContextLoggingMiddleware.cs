using System.Diagnostics;
using System.Security.Claims;

namespace TwitterClone.Infrastructure;

public sealed class RequestContextLoggingMiddleware(RequestDelegate next, ILogger<RequestContextLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers.TryGetValue("X-Correlation-ID", out var requestCorrelationId)
            ? requestCorrelationId.ToString()
            : context.TraceIdentifier;

        context.Response.Headers["X-Correlation-ID"] = correlationId;

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        finally
        {
            stopwatch.Stop();
            logger.LogInformation(
                "http_request_completed {Method} {Path} {StatusCode} {ElapsedMs} {CorrelationId} {UserId} {RemoteIp}",
                context.Request.Method,
                context.Request.Path.Value ?? string.Empty,
                context.Response.StatusCode,
                Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2),
                correlationId,
                context.User.FindFirstValue(ClaimTypes.NameIdentifier),
                context.Connection.RemoteIpAddress?.ToString());
        }
    }
}

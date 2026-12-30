using System.Security.Cryptography;
using System.Text;

namespace ImageResize.Sidecar;

internal sealed record SidecarSecurityConfig(
    string Token,
    IReadOnlySet<string> AllowedOrigins,
    Func<int> BoundPortProvider);

/// <summary>
/// Localhost sidecar security middleware matching ShoutingIguana's hardened contract:
/// strict Host check (421 anti-DNS-rebinding), exact Origin allowlist (403), CORS preflight caching,
/// constant-time Bearer token authentication (401), and defensive response headers.
/// </summary>
internal sealed class SidecarSecurityMiddleware(RequestDelegate next, SidecarSecurityConfig config)
{
    private readonly byte[] _expectedTokenBytes = Encoding.UTF8.GetBytes(config.Token);

    public async Task InvokeAsync(HttpContext ctx)
    {
        // Defensive headers on every response.
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers.XContentTypeOptions = "nosniff";
        ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

        // 1. Strict Host validation (anti-DNS-rebinding).
        var boundPort = config.BoundPortProvider();
        var host = ctx.Request.Host;
        var validHost =
            (string.Equals(host.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(host.Host, "localhost", StringComparison.OrdinalIgnoreCase)) &&
            (boundPort <= 0 || host.Port == boundPort);

        if (!validHost)
        {
            await WriteProblemAsync(ctx, StatusCodes.Status421MisdirectedRequest, "bad-host",
                "Host header must match the bound loopback port.");
            return;
        }

        // 2. Origin allowlist check when Origin header is present.
        var origin = ctx.Request.Headers.Origin.ToString();
        var hasOrigin = !string.IsNullOrEmpty(origin);
        if (hasOrigin)
        {
            if (!config.AllowedOrigins.Contains(origin))
            {
                await WriteProblemAsync(ctx, StatusCodes.Status403Forbidden, "origin-not-allowed",
                    "Request origin is not permitted.");
                return;
            }

            ctx.Response.Headers.AccessControlAllowOrigin = origin;
            ctx.Response.Headers.Vary = "Origin";
        }

        // 3. CORS preflight (no Authorization sent on OPTIONS).
        if (HttpMethods.IsOptions(ctx.Request.Method))
        {
            if (hasOrigin)
            {
                ctx.Response.Headers.AccessControlAllowMethods = "GET, POST, PUT, DELETE, OPTIONS";
                ctx.Response.Headers.AccessControlAllowHeaders = "authorization, content-type, last-event-id";
                ctx.Response.Headers.AccessControlMaxAge = "7200";
                if (string.Equals(ctx.Request.Headers["Access-Control-Request-Private-Network"], "true", StringComparison.OrdinalIgnoreCase))
                    ctx.Response.Headers["Access-Control-Allow-Private-Network"] = "true";
            }

            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        // 4. Constant-time Bearer token check.
        var auth = ctx.Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ", StringComparison.Ordinal) ||
            !TokenMatches(auth["Bearer ".Length..]))
        {
            await WriteProblemAsync(ctx, StatusCodes.Status401Unauthorized, "unauthorized",
                "Missing or invalid bearer token.");
            return;
        }

        await next(ctx);
    }

    private bool TokenMatches(string supplied)
    {
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        if (suppliedBytes.Length != _expectedTokenBytes.Length)
            return false;

        return CryptographicOperations.FixedTimeEquals(suppliedBytes, _expectedTokenBytes);
    }

    private static Task WriteProblemAsync(HttpContext ctx, int status, string type, string title)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json";
        return ctx.Response.WriteAsJsonAsync(new { type, title, status });
    }
}

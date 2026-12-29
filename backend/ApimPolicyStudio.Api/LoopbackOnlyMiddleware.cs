using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace ApimPolicyStudio.Api;

/// <summary>
/// The studio reads local folders, writes into repo checkouts, uses the developer's Azure sign-in
/// and calls downstream APIs as them. None of that may be reachable from another machine, so every
/// request must come from loopback with a loopback Host header (blocks DNS-rebinding from a browser).
///
/// Inside the local container (APIM_STUDIO_CONTAINER=1) traffic arrives from Docker's bridge
/// gateway instead of loopback. The host publishes the port on 127.0.0.1 only, so private-range
/// peers are accepted there — the Host and Origin checks still apply.
/// </summary>
public sealed class LoopbackOnlyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<LoopbackOnlyMiddleware> _logger;
    private readonly bool _containerMode = Environment.GetEnvironmentVariable("APIM_STUDIO_CONTAINER") == "1";

    public LoopbackOnlyMiddleware(RequestDelegate next, ILogger<LoopbackOnlyMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        var hostOk = IsLoopbackHost(context.Request.Host.Host);
        var remoteOk = remote != null && (IPAddress.IsLoopback(remote) || (_containerMode && IsPrivate(remote)));
        if (!remoteOk || !hostOk)
        {
            _logger.LogWarning("Rejected non-loopback request from {Remote} host {Host} to {Path}", remote, context.Request.Host, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "APIM Policy Studio only accepts requests from this machine." });
            return;
        }

        // Browsers send Origin on cross-site requests; only the studio's own dev origins may call the API
        var origin = context.Request.Headers.Origin.ToString();
        if (!string.IsNullOrEmpty(origin) && Uri.TryCreate(origin, UriKind.Absolute, out var o) && !IsLoopbackHost(o.Host))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "Cross-origin requests are not allowed." });
            return;
        }

        await _next(context);
    }

    private static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        host == "127.0.0.1" || host == "[::1]" || host == "::1";

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetwork) return ip.IsIPv6UniqueLocal || ip.IsIPv6LinkLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }
}

using Microsoft.AspNetCore.DataProtection;
using ApimPolicyStudio.Api;
using ApimPolicyStudio.Api.Jobs;
using ApimPolicyStudio.Core.Gateway;
using ApimPolicyStudio.Core.Services;

var builder = WebApplication.CreateBuilder(args);

// Never bind beyond loopback, whatever appsettings/--urls say — the gateway calls downstream APIs
// as the signed-in developer and the API can read/write local folders.
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 100 * 1024 * 1024;
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Serialize enums as kebab-case strings ("inbound", "on-error") — the
        // frontend filters and displays categories by these string values
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.KebabCaseLower));
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.SetIsOriginAllowed(origin => Uri.TryCreate(origin, UriKind.Absolute, out var u) &&
                                            (u.Host == "localhost" || u.Host == "127.0.0.1" || u.Host == "[::1]"))
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedHeaders("x-studio-trace-id");
    });
});

// Precedence: Storage:Directory in appsettings > APIM_STUDIO_DATA env var > LocalAppData.
var storageDirectory = builder.Configuration["Storage:Directory"];
if (string.IsNullOrWhiteSpace(storageDirectory))
{
    storageDirectory = Environment.GetEnvironmentVariable("APIM_STUDIO_DATA");
}
if (string.IsNullOrWhiteSpace(storageDirectory))
{
    storageDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ApimPolicyStudio");
}

var database = new StudioDatabase(Path.Combine(storageDirectory, "apim-policy-studio.db"));

// Container first boot: the host copies its gateway workspace to /seed; adopt it once.
var seedWorkspace = Environment.GetEnvironmentVariable("APIM_STUDIO_SEED") ?? "/seed/gateway-workspace.json";
if (Environment.GetEnvironmentVariable("APIM_STUDIO_CONTAINER") == "1" && File.Exists(seedWorkspace))
{
    File.Copy(seedWorkspace, Path.Combine(storageDirectory, "gateway-workspace.json"), overwrite: true);
    try { File.Delete(seedWorkspace); } catch { /* read-only seed is fine */ }
}

// Git tokens and AI keys are encrypted with Data Protection; on Windows the key ring itself is DPAPI-protected
// for the current user, so the SQLite file alone can't be used to recover a token.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("ApimPolicyStudio")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(storageDirectory, "keys")));
if (OperatingSystem.IsWindows())
{
    dataProtection.ProtectKeysWithDpapi();
}

builder.Services.AddSingleton(sp => new ApimPolicyStudio.Api.Services.GitService(
    database, sp.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(), storageDirectory));
builder.Services.AddSingleton(sp => new ApimPolicyStudio.Api.Services.DockerService(
    builder.Configuration, sp.GetRequiredService<IWebHostEnvironment>(), storageDirectory,
    sp.GetRequiredService<ILogger<ApimPolicyStudio.Api.Services.DockerService>>(), sp.GetRequiredService<JobService>()));
builder.Services.AddSingleton<JobService>();
// Background jobs call the studio's own endpoints; each endpoint has its own limits
builder.Services.AddHttpClient("jobs", c => c.Timeout = Timeout.InfiniteTimeSpan).RemoveAllLoggers();

builder.Services.AddSingleton<ApimPolicyStudio.Api.Services.AiService>();
// Local models can take minutes on a laptop
builder.Services.AddHttpClient("ai", c => c.Timeout = TimeSpan.FromMinutes(10));
builder.Services.AddSingleton<ApimPolicyStudio.Api.Services.TesterService>();
// The tester sets a timeout per request. No request logging: addresses can carry keys, and a load test sends thousands.
foreach (var (name, follow) in new[] { ("tester", true), ("tester-no-redirect", false) })
{
    builder.Services.AddHttpClient(name, c => c.Timeout = Timeout.InfiniteTimeSpan)
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = follow,
            UseCookies = false,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        .RemoveAllLoggers();
}
builder.Services.AddSingleton(database);
builder.Services.AddSingleton<ExpressionEngine>();
builder.Services.AddSingleton<PolicyTemplateService>();
builder.Services.AddSingleton<PolicyValidationService>();
builder.Services.AddSingleton(new PolicyFragmentService(database, Path.Combine(storageDirectory, "fragments.json")));
builder.Services.AddSingleton<ApimProjectGeneratorService>();
builder.Services.AddSingleton<ApimProjectImportService>();
builder.Services.AddSingleton<AzureApimImportService>();
builder.Services.AddSingleton<ProjectAnalysisService>();
builder.Services.AddSingleton<RepoExportService>();
builder.Services.AddSingleton(new ArtifactLibraryService(database, storageDirectory));
builder.Services.AddSingleton(new GatewayWorkspaceStore(storageDirectory));
builder.Services.AddSingleton<LocalGatewayService>();
builder.Services.AddHttpClient();
builder.Services.AddHttpClient("gateway", c => c.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        // Policies decide redirects (forward-request follow-redirects), and APIM doesn't send cookies
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = System.Net.DecompressionMethods.None
    });

var app = builder.Build();

app.UseMiddleware<LoopbackOnlyMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowFrontend");

// Container build: the Vue SPA is published into wwwroot and served by the API itself.
var spaIndex = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "index.html");
var serveSpa = File.Exists(spaIndex);
if (serveSpa)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseAuthorization();
app.UseMiddleware<ActionLogMiddleware>();
app.MapControllers();

// The local APIM gateway: point any client (API Tester, Postman, your app) at /gateway/<api-path>/...
app.Map("/gateway/{**path}", async (HttpContext http, LocalGatewayService gateway, CancellationToken ct) =>
{
    // "/gateway" with no API path is the studio page, not a gateway call (only reachable when the API serves the SPA)
    if (serveSpa && http.Request.RouteValues["path"] is null or "" && HttpMethods.IsGet(http.Request.Method) &&
        http.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
    {
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.SendFileAsync(spaIndex, ct);
        return;
    }
    var path = "/" + (http.Request.RouteValues["path"]?.ToString() ?? string.Empty);
    using var ms = new MemoryStream();
    await http.Request.Body.CopyToAsync(ms, ct);

    var input = new GatewayRequestInput
    {
        Method = http.Request.Method,
        Path = path,
        Query = http.Request.Query.ToDictionary(q => q.Key, q => q.Value.Select(v => v ?? string.Empty).ToArray(), StringComparer.OrdinalIgnoreCase),
        Headers = http.Request.Headers.ToDictionary(h => h.Key, h => h.Value.Select(v => v ?? string.Empty).ToArray(), StringComparer.OrdinalIgnoreCase),
        Body = ms.ToArray(),
        ClientIp = http.Request.Headers.TryGetValue("x-studio-client-ip", out var ip) && System.Net.IPAddress.TryParse(ip, out _)
            ? ip.ToString()
            : http.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1",
        Scheme = http.Request.Scheme,
        Host = http.Request.Host.Host,
        Port = http.Request.Host.Port ?? (http.Request.IsHttps ? 443 : 80)
    };
    input.Headers.Remove("x-studio-client-ip");
    // A load test would push every useful trace out of the list
    input.KeepTrace = !input.Headers.Remove("x-studio-no-trace");
    // Browsers can't set Origin; the API Tester sends x-studio-origin to test CORS policies
    if (input.Headers.Remove("x-studio-origin", out var testOrigin) && testOrigin.Length > 0)
    {
        input.Headers["Origin"] = testOrigin;
    }

    var result = await gateway.HandleAsync(input, ct);

    http.Response.StatusCode = result.StatusCode;
    var feature = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>();
    if (feature != null) feature.ReasonPhrase = result.StatusReason;
    foreach (var (k, v) in result.Headers)
    {
        if (k.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) || k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
        http.Response.Headers[k] = v;
    }
    http.Response.Headers["Access-Control-Expose-Headers"] = "x-studio-trace-id";
    if (result.Body.Length > 0 && http.Request.Method != "HEAD")
    {
        await http.Response.Body.WriteAsync(result.Body, ct);
    }
}).ExcludeFromDescription();

if (serveSpa)
{
    // Client-side routes (/settings, /traces ...); /api and /gateway/* endpoints match first
    app.MapFallbackToFile("index.html");
}

// Opens the log now, so jobs cut off by the last shutdown are marked before anyone looks
app.Services.GetRequiredService<JobService>();
app.Run();

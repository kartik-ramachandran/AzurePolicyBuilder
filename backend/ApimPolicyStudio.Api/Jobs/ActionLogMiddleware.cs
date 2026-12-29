using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApimPolicyStudio.Api.Jobs;

/// <summary>
/// Logs every request that does something. When the page asks for it (X-Studio-Job), slow ones become
/// background jobs: the caller gets the job at once, and the same endpoint is then called from here,
/// so it no longer matters whether the page is still open.
/// </summary>
public sealed class ActionLogMiddleware(RequestDelegate next, JobService jobs, IHttpClientFactory http, IServiceProvider services, ILogger<ActionLogMiddleware> logger)
{
    public const string AskHeader = "X-Studio-Job";
    public const string IdHeader = "X-Studio-Job-Id";
    private const string RunHeader = "X-Studio-Job-Run";
    /// <summary>Marks our own calls. Random per start, so nobody else can pass for one and skip the log.</summary>
    private static readonly string RunKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var ownCall = request.Headers[RunHeader] == RunKey;
        if (!ownCall) request.Headers.Remove(IdHeader);
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        if (ownCall || route == null || !route.TrimStart('/').StartsWith("api/", StringComparison.OrdinalIgnoreCase)
            || HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method)
            || ActionCatalog.Find(request.Method, route) is not { } action)
        {
            await next(context);
            return;
        }

        request.EnableBuffering(1024 * 1024);
        using var copy = new MemoryStream();
        await request.Body.CopyToAsync(copy, context.RequestAborted);
        request.Body.Position = 0;
        var body = copy.ToArray();
        var title = TitleOf(action, context, body);

        if (action.Background && request.Headers.ContainsKey(AskHeader))
        {
            var stop = new CancellationTokenSource();
            var job = jobs.Begin(action.Kind, title, action.Page, background: true, action.CanCancel ? stop.Cancel : null);
            _ = Task.Run(() => RunAsync(job.Id, request.Method, $"{request.Scheme}://localhost:{context.Connection.LocalPort}{request.Path}{request.QueryString}", request.ContentType, body, stop));
            // Quick work is over by now, which saves the page from asking again
            await jobs.WaitAsync(job.Id, TimeSpan.FromMilliseconds(500));
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            await context.Response.WriteAsJsonAsync(jobs.Get(job.Id) ?? job, Json);
            return;
        }

        // Answered in the request itself: keep the response to see how it went
        var id = action.LogsItself ? null : jobs.Begin(action.Kind, title, action.Page, background: false).Id;
        var original = context.Response.Body;
        using var response = new MemoryStream();
        context.Response.Body = response;
        try
        {
            await next(context);
            var status = context.Response.StatusCode;
            if (id == null && status >= 400) id = jobs.Begin(action.Kind, title, action.Page, background: false).Id;
            if (id != null)
            {
                var (ok, message) = Outcome(status, context.Response.ContentType, response);
                jobs.End(id, ok ? "done" : "failed", message);
            }
        }
        catch (Exception ex)
        {
            if (id != null) jobs.End(id, ex is OperationCanceledException ? "cancelled" : "failed", ex is OperationCanceledException ? "The page was closed." : ex.Message);
            context.Response.Body = original;
            throw;
        }
        context.Response.Body = original;
        response.Position = 0;
        await response.CopyToAsync(original, context.RequestAborted);
    }

    private async Task RunAsync(string id, string method, string url, string? contentType, byte[] body, CancellationTokenSource stop)
    {
        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(method), url);
            message.Headers.Add(RunHeader, RunKey);
            message.Headers.Add(IdHeader, id);
            if (body.Length > 0 || contentType != null)
            {
                message.Content = new ByteArrayContent(body);
                if (contentType != null) message.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }
            using var response = await http.CreateClient("jobs").SendAsync(message, stop.Token);
            var bytes = await response.Content.ReadAsByteArrayAsync(stop.Token);
            var type = response.Content.Headers.ContentType?.ToString();
            var (ok, text) = Outcome((int)response.StatusCode, type, new MemoryStream(bytes, 0, bytes.Length, false, publiclyVisible: true));
            jobs.End(id, ok ? "done" : "failed", text, new JobResult((int)response.StatusCode, type, bytes));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            jobs.End(id, "cancelled", null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {Id} failed", id);
            jobs.End(id, "failed", ex.Message);
        }
        finally { stop.Dispose(); }
    }

    private string TitleOf(ActionInfo action, HttpContext context, byte[] body)
    {
        var request = context.Request;
        try
        {
            JsonElement? json = null;
            string? file = null;
            if (body.Length > 0 && request.HasJsonContentType())
            {
                using var doc = JsonDocument.Parse(body);
                json = doc.RootElement.Clone();
            }
            else if (request.HasFormContentType)
            {
                var m = Regex.Match(Encoding.UTF8.GetString(body, 0, Math.Min(body.Length, 2048)), "filename=\"([^\"]+)\"");
                if (m.Success) file = m.Groups[1].Value;
            }
            return action.Title(new ActionRequest(services, request.RouteValues, request.Query, json, file)).Trim();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return $"{request.Method} {request.Path}"; // a body that isn't JSON; the endpoint will refuse it
        }
    }

    /// <summary>Some endpoints answer 200 with ok: false; their message says what went wrong.</summary>
    private static (bool Ok, string? Message) Outcome(int status, string? type, MemoryStream body)
    {
        var ok = status < 400;
        if (type?.Contains("json", StringComparison.OrdinalIgnoreCase) == true && body.Length > 0 && (body.Length < 4 * 1024 * 1024 || !ok))
        {
            try
            {
                using var doc = JsonDocument.Parse(body.GetBuffer().AsMemory(0, (int)body.Length));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    string? Text(string name) => doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    if (doc.RootElement.TryGetProperty("ok", out var flag) && flag.ValueKind == JsonValueKind.False) ok = false;
                    // A saved request can pass or fail its checks; both are a finished action
                    return (ok, ok ? Text("message") ?? Text("logMessage") : Text("error") ?? Text("message") ?? Text("title") ?? $"Status {status}");
                }
            }
            catch (JsonException) { /* not what it says it is */ }
        }
        return (ok, ok ? null : $"Status {status}");
    }
}

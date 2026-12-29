using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApimPolicyStudio.Api.Jobs;
using ApimPolicyStudio.Core.Gateway;
using ApimPolicyStudio.Core.Services;
using Microsoft.AspNetCore.DataProtection;

namespace ApimPolicyStudio.Api.Services;

public sealed record TestPair(string? Key, string? Value);

public sealed record TestAuth(string? Token, string? Key, string? Value, string? Username, string? Password);

/// <summary>What makes a response a pass. Empty means "any 2xx".</summary>
public sealed record TestChecks(string? Status, string? BodyContains, int? MaxMs);

public sealed record TestRequest(
    string? Name, string? Mode, string? Method, string? Url, List<TestPair>? Headers,
    string? BodyType, string? Body, List<TestPair>? FormData, string? AuthType, TestAuth? Auth,
    string? Subscription, string? Origin, int? TimeoutSeconds, bool? FollowRedirects, TestChecks? Checks);

public sealed record SendInput(TestRequest Request, string? RunId, string? RunName);

public sealed record RunInput(string Name, List<TestRequest> Requests);

public sealed record LoadInput(TestRequest Request, int Users, int Seconds, int RampSeconds);

public sealed record TestResult
{
    public string Id { get; init; } = Guid.NewGuid().ToString("n");
    public DateTime At { get; init; } = DateTime.UtcNow;
    public string? RunId { get; init; }
    public string? RunName { get; init; }
    public string Name { get; init; } = "";
    public string Mode { get; init; } = "direct";
    public string Method { get; init; } = "GET";
    public string Url { get; init; } = "";
    /// <summary>0 when no response came back.</summary>
    public int Status { get; init; }
    public string StatusText { get; init; } = "";
    public double TimeMs { get; init; }
    public long Size { get; init; }
    public bool Passed { get; init; }
    /// <summary>Why it failed; empty when it passed.</summary>
    public string Reason { get; init; } = "";
    public string? TraceId { get; init; }
    public bool TimedOut { get; init; }
    /// <summary>Only filled when one result is asked for.</summary>
    public TestDetail? Detail { get; init; }
}

public sealed record TestDetail(Dictionary<string, string> Headers, string? Body, bool Binary, bool Truncated);

public sealed record EndpointStats(string Method, string Url, string Mode, int Count, int Failed, double AverageMs, double MaxMs, int LastStatus);

public sealed record RunSummary(string Id, string Name, DateTime At, int Total, int Passed, double TimeMs);

public sealed record TestSummary(int Total, int Passed, double AverageMs, double P95Ms, List<EndpointStats> Slowest, List<EndpointStats> Failing, List<RunSummary> Runs);

/// <summary>A problem the user can act on; the message is shown as is.</summary>
public sealed class TesterException(string message) : Exception(message);

/// <summary>
/// The API Tester's server half. Requests are sent from here, so a browser's CORS rules don't get in
/// the way, and every result is kept. Response details are encrypted: they can hold tokens and customer data.
/// </summary>
public sealed class TesterService
{
    private const int KeepResults = 1000;
    private const int KeepLoads = 50;
    private const int ShowBytes = 5 * 1024 * 1024;
    private const int StoreChars = 256 * 1024;
    private const string Mask = "••••";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Regex MethodName = new("^[A-Z]{1,20}$", RegexOptions.Compiled);

    private readonly StudioDatabase _db;
    private readonly IDataProtector _protector;
    private readonly IHttpClientFactory _http;
    private readonly GatewayWorkspaceStore _workspace;
    private readonly ILogger<TesterService> _logger;
    private readonly JobService _jobs;
    private readonly object _loadLock = new();
    private LoadRun? _load;

    public TesterService(StudioDatabase db, IDataProtectionProvider protection, IHttpClientFactory http, GatewayWorkspaceStore workspace, JobService jobs, ILogger<TesterService> logger)
    {
        _db = db;
        _protector = protection.CreateProtector("ApimPolicyStudio.TestResult.v1");
        _http = http;
        _workspace = workspace;
        _jobs = jobs;
        _logger = logger;
        Execute(@"CREATE TABLE IF NOT EXISTS TestResults (
    Seq INTEGER PRIMARY KEY AUTOINCREMENT,
    Id TEXT NOT NULL UNIQUE,
    RunId TEXT,
    SummaryJson TEXT NOT NULL,
    DetailProtected TEXT
);
CREATE TABLE IF NOT EXISTS TestLoads (
    Seq INTEGER PRIMARY KEY AUTOINCREMENT,
    Id TEXT NOT NULL UNIQUE,
    ReportJson TEXT NOT NULL
);");
    }

    // ------------------------------------------------------------------ one request

    /// <param name="self">This server's own address, for calls through the local gateway.</param>
    public async Task<TestResult> SendAsync(SendInput input, string self, CancellationToken ct)
    {
        var plan = Plan(input.Request, self);
        var outcome = await SendOnceAsync(plan, ShowBytes, keepBody: true, trace: true, ct);
        ct.ThrowIfCancellationRequested();

        var result = new TestResult
        {
            RunId = Blank(input.RunId),
            RunName = Blank(input.RunName),
            Name = Blank(input.Request.Name) ?? "",
            Mode = plan.Gateway ? "gateway" : "direct",
            Method = plan.Method,
            Url = ActionCatalog.Address(plan.DisplayUrl),
            Status = outcome.Status,
            StatusText = outcome.StatusText,
            TimeMs = Math.Round(outcome.Ms, 1),
            Size = outcome.Size,
            Passed = outcome.Reason.Length == 0,
            Reason = plan.Hide(outcome.Reason),
            TimedOut = outcome.TimedOut,
            TraceId = outcome.Headers.GetValueOrDefault("x-studio-trace-id"),
            Detail = new TestDetail(
                outcome.Headers.ToDictionary(h => h.Key, h => plan.Hide(h.Value)),
                outcome.Body == null ? null : plan.Hide(outcome.Body), outcome.Binary, outcome.Truncated)
        };
        Store(result);
        return result;
    }

    /// <summary>One after another: later requests often depend on earlier ones. Results are kept as they come in, under the job's id.</summary>
    public async Task<object> RunAsync(RunInput input, string self, string? jobId, CancellationToken ct)
    {
        if (input.Requests.Count == 0) throw new TesterException("This collection has no requests.");
        var runId = jobId ?? Guid.NewGuid().ToString("n");
        var passed = 0;
        for (var i = 0; i < input.Requests.Count; i++)
        {
            _jobs.Progress(runId, $"{i} of {input.Requests.Count} done");
            var request = input.Requests[i];
            try
            {
                if ((await SendAsync(new SendInput(request, runId, input.Name), self, ct)).Passed) passed++;
            }
            catch (TesterException ex)
            {
                // It can't be sent as it is written; the rest still can
                Store(new TestResult
                {
                    RunId = runId, RunName = input.Name, Name = Blank(request.Name) ?? "", Mode = request.Mode == "gateway" ? "gateway" : "direct", Method = Blank(request.Method) ?? "GET",
                    Url = ActionCatalog.Address(request.Url ?? ""), Reason = ex.Message, Detail = new TestDetail(new(), null, false, false)
                });
            }
        }
        return new { runId, input.Name, total = input.Requests.Count, passed, message = $"{passed} of {input.Requests.Count} passed" };
    }

    /// <summary>The results of one run so far, in the order they were sent.</summary>
    public List<TestResult> RunResults(string runId) =>
        Query("SELECT SummaryJson FROM TestResults WHERE RunId = $run ORDER BY Seq", r => JsonSerializer.Deserialize<TestResult>(r.GetString(0), Json)!, ("$run", runId));

    private sealed record RequestPlan(
        bool Gateway, string Method, Uri Uri, string DisplayUrl, List<KeyValuePair<string, string>> Headers, Func<HttpContent?> Content,
        TimeSpan Timeout, bool FollowRedirects, List<(int From, int To)> Statuses, string StatusText, string? BodyContains, int? MaxMs, string? AddedKey)
    {
        /// <summary>The local subscription key is added on the server; it must not reach the browser if an API echoes it.</summary>
        public string Hide(string text) => string.IsNullOrEmpty(AddedKey) ? text : text.Replace(AddedKey, Mask, StringComparison.Ordinal);
    }

    private sealed record Outcome(int Status, string StatusText, double Ms, long Size, Dictionary<string, string> Headers, string? Body, bool Binary, bool Truncated, string Reason, bool TimedOut);

    private RequestPlan Plan(TestRequest r, string self)
    {
        var method = (Blank(r.Method) ?? "GET").ToUpperInvariant();
        if (!MethodName.IsMatch(method)) throw new TesterException("That isn't a valid HTTP method.");
        var url = Blank(r.Url) ?? throw new TesterException("Enter a URL.");
        var gateway = r.Mode == "gateway";

        var headers = (r.Headers ?? new()).Where(h => !string.IsNullOrWhiteSpace(h.Key) && !string.IsNullOrEmpty(h.Value))
            .Select(h => KeyValuePair.Create(h.Key!.Trim(), h.Value!)).ToList();
        void Set(string key, string value) { headers.RemoveAll(h => h.Key.Equals(key, StringComparison.OrdinalIgnoreCase)); headers.Add(new(key, value)); }

        var a = r.Auth;
        if (r.AuthType == "bearer" && !string.IsNullOrEmpty(a?.Token)) Set("Authorization", "Bearer " + a.Token);
        else if (r.AuthType == "apikey" && !string.IsNullOrWhiteSpace(a?.Key) && !string.IsNullOrEmpty(a.Value)) Set(a.Key.Trim(), a.Value);
        else if (r.AuthType == "basic" && !string.IsNullOrEmpty(a?.Username)) Set("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{a.Username}:{a.Password}")));

        string? addedKey = null;
        Uri uri;
        if (gateway)
        {
            var path = Regex.Replace(url, "^/?gateway(?=/)", "");
            url = path.StartsWith('/') ? path : "/" + path;
            if (!Uri.TryCreate(self + "/gateway" + url, UriKind.Absolute, out uri!)) throw new TesterException("That isn't a valid gateway path.");
            if (Blank(r.Subscription) is { } name)
            {
                addedKey = _workspace.Current.Subscriptions.FirstOrDefault(s => s.Name == name)?.Key
                    ?? throw new TesterException($"There is no local subscription called '{name}'. Pick another one, or add it under Local Gateway.");
                Set("Ocp-Apim-Subscription-Key", addedKey);
            }
            if (Blank(r.Origin) is { } origin) Set("x-studio-origin", origin);
        }
        else
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri!) || (uri.Scheme != "http" && uri.Scheme != "https"))
                throw new TesterException("Enter a full address that starts with http:// or https://.");
            if (DockerService.RunningInContainer && uri.IsLoopback)
            {
                // Inside the container "localhost" is the container; the user means their own machine
                if (!headers.Any(h => h.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))) headers.Add(new("Host", uri.Authority));
                uri = new UriBuilder(uri) { Host = "host.docker.internal" }.Uri;
            }
        }

        foreach (var h in headers)
            if (h.Key.Any(c => c <= ' ' || c > '~' || c == ':') || h.Value.Any(c => c is '\r' or '\n' or '\0'))
                throw new TesterException($"The header '{h.Key}' has characters that aren't allowed.");

        var timeout = r.TimeoutSeconds ?? 30;
        if (timeout is < 1 or > 600) throw new TesterException("The timeout must be between 1 and 600 seconds.");
        if (r.Checks?.MaxMs is < 1) throw new TesterException("The slowest allowed time must be at least 1 ms.");
        var statusText = Blank(r.Checks?.Status) ?? "2xx";
        return new RequestPlan(gateway, method, uri, url, headers, ContentFor(r, headers), TimeSpan.FromSeconds(timeout), r.FollowRedirects ?? true,
            ParseStatuses(statusText), statusText, string.IsNullOrEmpty(r.Checks?.BodyContains) ? null : r.Checks.BodyContains, r.Checks?.MaxMs, addedKey);
    }

    private static Func<HttpContent?> ContentFor(TestRequest r, List<KeyValuePair<string, string>> headers)
    {
        var type = headers.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value;
        if (r.BodyType == "form")
        {
            var fields = (r.FormData ?? new()).Where(f => !string.IsNullOrEmpty(f.Key)).Select(f => KeyValuePair.Create(f.Key!, f.Value ?? "")).ToList();
            if (type?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) == true) return () => new FormUrlEncodedContent(fields);
            return () =>
            {
                var form = new MultipartFormDataContent();
                foreach (var (k, v) in fields) form.Add(new StringContent(v), "\"" + k.Replace("\"", "%22") + "\"");
                return form;
            };
        }
        if (r.BodyType is null or "none" || string.IsNullOrEmpty(r.Body)) return () => null;

        var fallback = r.BodyType switch { "json" => "application/json", "xml" => "application/xml", _ => "text/plain" };
        // New requests start with a JSON content type; don't send XML or text under it
        if (type == null || (r.BodyType != "json" && type.Equals("application/json", StringComparison.OrdinalIgnoreCase))) type = fallback;
        var bytes = Encoding.UTF8.GetBytes(r.Body);
        return () =>
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.TryAddWithoutValidation("Content-Type", type);
            return content;
        };
    }

    private static List<(int, int)> ParseStatuses(string text)
    {
        var ranges = new List<(int, int)>();
        foreach (var part in text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Regex.Match(part, "^([1-5])xx$", RegexOptions.IgnoreCase);
            if (m.Success) { var h = int.Parse(m.Groups[1].Value) * 100; ranges.Add((h, h + 99)); continue; }
            m = Regex.Match(part, "^([1-5][0-9]{2})(?:-([1-5][0-9]{2}))?$");
            if (!m.Success) throw new TesterException($"'{part}' isn't a status. Use 200, 2xx, 200-204 or a list such as 200, 404.");
            var from = int.Parse(m.Groups[1].Value);
            ranges.Add((from, m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : from));
        }
        return ranges;
    }

    private async Task<Outcome> SendOnceAsync(RequestPlan plan, int maxBytes, bool keepBody, bool trace, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(plan.Timeout);
        var watch = Stopwatch.StartNew();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Outcome Failed(string reason, bool timedOut = false) => new(0, "", watch.Elapsed.TotalMilliseconds, 0, headers, null, false, false, reason, timedOut);
        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(plan.Method), plan.Uri) { Content = plan.Content() };
            foreach (var (k, v) in plan.Headers)
            {
                if (k.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
                {
                    // The body sets its own type and length
                    if (message.Content != null && !k.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && !k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        message.Content.Headers.TryAddWithoutValidation(k, v);
                }
                else if (k.Equals("Host", StringComparison.OrdinalIgnoreCase)) message.Headers.Host = v;
                else if (!k.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)) message.Headers.TryAddWithoutValidation(k, v);
            }
            if (!message.Headers.Contains("User-Agent")) message.Headers.TryAddWithoutValidation("User-Agent", "APIM-Policy-Studio");
            if (!message.Headers.Contains("Accept")) message.Headers.TryAddWithoutValidation("Accept", "*/*");
            if (plan.Gateway && !trace) message.Headers.TryAddWithoutValidation("x-studio-no-trace", "1");

            using var response = await _http.CreateClient(plan.FollowRedirects ? "tester" : "tester-no-redirect").SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            foreach (var h in response.Headers.Concat(response.Content.Headers)) headers[h.Key] = string.Join(", ", h.Value);

            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            var needText = keepBody || plan.BodyContains != null;
            using var kept = new MemoryStream();
            var buffer = new byte[16 * 1024];
            long size = 0;
            var truncated = false;
            for (int n; (n = await stream.ReadAsync(buffer, limit.Token)) > 0;)
            {
                size += n;
                if (needText) kept.Write(buffer, 0, (int)Math.Min(n, Math.Max(0, maxBytes - kept.Length)));
                if (size > maxBytes) { truncated = true; break; }
            }
            var ms = watch.Elapsed.TotalMilliseconds;

            var bytes = kept.ToArray();
            var binary = !IsText(response.Content.Headers.ContentType, bytes);
            var text = !needText || binary ? null : Decode(response.Content.Headers.ContentType?.CharSet, bytes);

            var reasons = new List<string>();
            var status = (int)response.StatusCode;
            if (!plan.Statuses.Any(s => status >= s.From && status <= s.To)) reasons.Add($"Got {status}, expected {plan.StatusText}");
            if (plan.BodyContains != null && text?.Contains(plan.BodyContains, StringComparison.Ordinal) != true) reasons.Add($"The body doesn't contain \"{plan.BodyContains}\"");
            if (plan.MaxMs is { } max && ms > max) reasons.Add($"Took {ms:0} ms, allowed {max} ms");
            return new Outcome(status, response.ReasonPhrase ?? "", ms, size, headers, keepBody ? text : null, binary, truncated, string.Join(". ", reasons), false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed($"No full response within {plan.Timeout.TotalSeconds:0} second{(plan.Timeout.TotalSeconds == 1 ? "" : "s")}", timedOut: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or FormatException)
        {
            return Failed(ex is HttpRequestException { InnerException: System.Security.Authentication.AuthenticationException inner }
                ? "The secure connection failed: " + inner.Message : ex.Message);
        }
    }

    private static bool IsText(MediaTypeHeaderValue? type, byte[] bytes)
    {
        var m = type?.MediaType?.ToLowerInvariant() ?? "";
        if (m.StartsWith("text/") || m.Contains("json") || m.Contains("xml") || m.Contains("javascript") || m.Contains("yaml") || m.Contains("x-www-form-urlencoded")) return true;
        if (m.StartsWith("image/") || m.StartsWith("audio/") || m.StartsWith("video/") || m.StartsWith("font/")) return false;
        return Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, 2048)) < 0;
    }

    private static string Decode(string? charset, byte[] bytes)
    {
        var encoding = Encoding.UTF8;
        try { if (!string.IsNullOrEmpty(charset)) encoding = Encoding.GetEncoding(charset.Trim('"')); } catch (ArgumentException) { /* unknown name: UTF-8 */ }
        using var reader = new StreamReader(new MemoryStream(bytes), encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    // ------------------------------------------------------------------ results

    private void Store(TestResult result)
    {
        var body = result.Detail!.Body;
        var detail = body is { Length: > StoreChars } ? result.Detail with { Body = body[..StoreChars], Truncated = true } : result.Detail;
        Execute(@"INSERT INTO TestResults (Id, RunId, SummaryJson, DetailProtected) VALUES ($id, $run, $summary, $detail);
DELETE FROM TestResults WHERE Seq <= (SELECT MAX(Seq) FROM TestResults) - $keep;",
            ("$id", result.Id), ("$run", result.RunId), ("$summary", JsonSerializer.Serialize(result with { Detail = null }, Json)),
            ("$detail", _protector.Protect(JsonSerializer.Serialize(detail, Json))), ("$keep", KeepResults));
    }

    public List<TestResult> Results() =>
        Query("SELECT SummaryJson FROM TestResults ORDER BY Seq DESC", r => JsonSerializer.Deserialize<TestResult>(r.GetString(0), Json)!);

    public TestResult? Result(string id) =>
        Query("SELECT SummaryJson, DetailProtected FROM TestResults WHERE Id = $id", r =>
        {
            var result = JsonSerializer.Deserialize<TestResult>(r.GetString(0), Json)!;
            try { return r.IsDBNull(1) ? result : result with { Detail = JsonSerializer.Deserialize<TestDetail>(_protector.Unprotect(r.GetString(1)), Json) }; }
            catch (CryptographicException) { return result; } // written under another Windows account or key ring
        }, ("$id", id)).FirstOrDefault();

    public void ClearResults() => Execute("DELETE FROM TestResults");

    public static TestSummary Summarise(List<TestResult> results)
    {
        // A refused connection says nothing about how fast an API is; a timeout does
        static bool Timed(TestResult r) => r.Status != 0 || r.TimedOut;
        // Results come newest first
        var endpoints = results.GroupBy(r => (r.Method, Url: r.Url.Split('?', '#')[0], r.Mode)).Select(g => new EndpointStats(
            g.Key.Method, g.Key.Url, g.Key.Mode, g.Count(), g.Count(r => !r.Passed), Math.Round(g.Where(Timed).Select(r => r.TimeMs).DefaultIfEmpty().Average(), 1), g.Where(Timed).Select(r => r.TimeMs).DefaultIfEmpty().Max(), g.First().Status)).ToList();
        var times = results.Where(Timed).Select(r => r.TimeMs).OrderBy(t => t).ToList();
        return new TestSummary(results.Count, results.Count(r => r.Passed),
            times.Count == 0 ? 0 : Math.Round(times.Average(), 1),
            times.Count == 0 ? 0 : times[(int)Math.Ceiling(times.Count * 0.95) - 1],
            endpoints.Where(e => e.MaxMs > 0).OrderByDescending(e => e.AverageMs).Take(5).ToList(),
            endpoints.Where(e => e.Failed > 0).OrderByDescending(e => e.Failed).ThenByDescending(e => (double)e.Failed / e.Count).Take(5).ToList(),
            results.Where(r => r.RunId != null).GroupBy(r => r.RunId!).Take(10).Select(g => new RunSummary(
                g.Key, g.First().RunName ?? "Collection", g.Last().At, g.Count(), g.Count(r => r.Passed), Math.Round(g.Sum(r => r.TimeMs), 1))).ToList());
    }

    // ------------------------------------------------------------------ load test

    public LoadReport StartLoad(LoadInput input, string self)
    {
        if (input.Users is < 1 or > 200) throw new TesterException("Users must be between 1 and 200.");
        if (input.Seconds is < 1 or > 600) throw new TesterException("The test can run for 1 to 600 seconds.");
        if (input.RampSeconds < 0 || input.RampSeconds >= input.Seconds) throw new TesterException("The build-up time must be shorter than the test.");
        var plan = Plan(input.Request, self);
        lock (_loadLock)
        {
            if (_load is { Running: true }) throw new TesterException("A load test is already running. Stop it first.");
            _load = new LoadRun(Blank(input.Request.Name) ?? "", plan.Gateway ? "gateway" : "direct", plan.Method, ActionCatalog.Address(plan.DisplayUrl), input.Users, input.Seconds, input.RampSeconds, (int)plan.Timeout.TotalSeconds);
            var run = _load;
            var what = run.Name.Length > 0 ? run.Name : $"{plan.Method} {ActionCatalog.Address(plan.DisplayUrl)}";
            var job = _jobs.Begin("load-test", $"Load test {what} ({ActionCatalog.Plural(input.Users, "user")}, {input.Seconds} s)", "/api-tester?tab=load", background: true, run.Cancel);
            _ = Task.Run(() => RunLoadAsync(run, plan, job.Id));
            return run.Report();
        }
    }

    private async Task RunLoadAsync(LoadRun run, RequestPlan plan, string jobId)
    {
        async Task User(int index)
        {
            try
            {
                var wait = run.RampSeconds * 1000.0 * index / run.Users;
                if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait), run.Stop);
                while (run.Elapsed.TotalSeconds < run.Seconds)
                {
                    run.Started();
                    var o = await SendOnceAsync(plan, ShowBytes, keepBody: false, trace: false, run.Stop);
                    run.Record(o.Status, o.Ms, o.Reason.Length == 0, plan.Hide(o.Status == 0 ? o.Reason : ""), o.TimedOut);
                    // Nothing answered: don't spin on a dead address
                    if (o.Status == 0 && !o.TimedOut) await Task.Delay(200, run.Stop);
                }
            }
            catch (OperationCanceledException) { /* stopped */ }
        }

        try
        {
            await Task.WhenAll(Enumerable.Range(0, run.Users).Select(i => Task.Run(() => User(i))));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The load test failed");
            run.Problem("The load test itself failed: " + ex.Message);
        }
        run.Finish();
        try
        {
            Execute(@"INSERT INTO TestLoads (Id, ReportJson) VALUES ($id, $report);
DELETE FROM TestLoads WHERE Seq <= (SELECT MAX(Seq) FROM TestLoads) - $keep;", ("$id", run.Id), ("$report", JsonSerializer.Serialize(run.Report(), Json)), ("$keep", KeepLoads));
        }
        catch (Exception ex) { _logger.LogError(ex, "The load test report could not be saved"); }
        var report = run.Report();
        _jobs.End(jobId, report.Stopped ? "cancelled" : "done", $"{report.Total:N0} requests, {report.PerSecond:N1} a second, p95 {report.P95Ms:N0} ms, {report.Failed:N0} failed");
    }

    public LoadReport? Load(string id) =>
        _load is { } run && run.Id == id ? run.Report()
            : Query("SELECT ReportJson FROM TestLoads WHERE Id = $id", r => JsonSerializer.Deserialize<LoadReport>(r.GetString(0), Json)!, ("$id", id)).FirstOrDefault();

    public LoadReport? CurrentLoad() => _load is { Running: true } run ? run.Report() : null;

    public void StopLoad(string id) { if (_load is { } run && run.Id == id) run.Cancel(); }

    public List<LoadReport> Loads() =>
        Query("SELECT ReportJson FROM TestLoads ORDER BY Seq DESC", r => JsonSerializer.Deserialize<LoadReport>(r.GetString(0), Json)!);

    public void ClearLoads() => Execute("DELETE FROM TestLoads");

    // ------------------------------------------------------------------ helpers

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void Execute(string sql, params (string Name, object? Value)[] args) => Command(sql, args, c => c.ExecuteNonQuery());

    private List<T> Query<T>(string sql, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> map, params (string Name, object? Value)[] args) => Command(sql, args, c =>
    {
        var list = new List<T>();
        using var reader = c.ExecuteReader();
        while (reader.Read()) list.Add(map(reader));
        return list;
    });

    private T Command<T>(string sql, (string Name, object? Value)[] args, Func<Microsoft.Data.Sqlite.SqliteCommand, T> run)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return run(command);
    }
}

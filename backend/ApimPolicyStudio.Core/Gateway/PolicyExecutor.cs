using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ApimPolicyStudio.Core.Gateway.Runtime;
using Azure.Core;
using Azure.Identity;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ApimPolicyStudio.Core.Gateway;

/// <summary>Thrown by return-response / failed checks to stop the current pipeline stage.</summary>
internal sealed class ReturnResponseSignal : Exception
{
    public ReturnResponseSignal() : base("return-response") { }
}

/// <summary>A policy failure that should route to on-error, like APIM's runtime errors.</summary>
internal sealed class PolicyRuntimeException : Exception
{
    public PolicyRuntimeException(string source, string reason, string message, Exception? inner = null)
        : base(message, inner)
    {
        Source = source;
        Reason = reason;
    }

    public new string Source { get; }
    public string Reason { get; }
}

public sealed class ExecutionEnvironment
{
    public required IReadOnlyDictionary<string, string> BackendUrls { get; init; }
    public required HttpClient Http { get; init; }
    public required GatewayState State { get; init; }
    public required ExpressionEngine Expressions { get; init; }
    public Func<string, CancellationToken, Task<string>>? ManagedIdentityToken { get; init; }
    public bool AllowManagedIdentity { get; init; } = true;
    public string? ServiceUrlFallback { get; init; }
    public string? MockExample { get; init; }
}

/// <summary>Executes an effective policy against a request context, producing a step-by-step trace.</summary>
public sealed class PolicyExecutor
{
    private readonly ExecutionEnvironment _env;
    private readonly GatewayContext _ctx;
    private readonly GatewayTrace _trace;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _depth;
    private string _section = "inbound";
    private bool _forwarded;
    private bool _responseReady;

    private static readonly DefaultAzureCredential Credential = new(new DefaultAzureCredentialOptions
    {
        ExcludeInteractiveBrowserCredential = true
    });

    private static readonly Dictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> OidcCache = new();

    public PolicyExecutor(ExecutionEnvironment env, GatewayContext ctx, GatewayTrace trace)
    {
        _env = env;
        _ctx = ctx;
        _trace = trace;
    }

    public async Task RunAsync(XElement effective, CancellationToken ct)
    {
        var inbound = effective.Element("inbound");
        var backend = effective.Element("backend");
        var outbound = effective.Element("outbound");
        var onError = effective.Element("on-error");

        try
        {
            if (!await RunSectionAsync("inbound", inbound, ct)) return;
            if (!_responseReady)
            {
                if (!await RunSectionAsync("backend", backend, ct)) return;
                if (!_forwarded && !_responseReady)
                {
                    Info("backend", "No forward-request in the backend section — the request is not sent downstream.", "warning");
                }
            }
            await RunSectionAsync("outbound", outbound, ct);
        }
        catch (PolicyRuntimeException ex)
        {
            await HandleErrorAsync(onError, ex.Source, ex.Reason, ex.Message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await HandleErrorAsync(onError, _section, "PolicyError", ex.Message, ct);
        }
    }

    /// <summary>Returns false when a return-response ended the pipeline (outbound must not run).</summary>
    private async Task<bool> RunSectionAsync(string name, XElement? section, CancellationToken ct)
    {
        _section = name;
        _ctx.Section = name;
        if (section == null) return true;
        Info(name, $"── {name} ──", "info");
        try
        {
            await RunChildrenAsync(section, ct);
            return true;
        }
        catch (ReturnResponseSignal)
        {
            _responseReady = true;
            Info(name, "return-response ended the pipeline; remaining policies and outbound are skipped.", "info");
            return false;
        }
    }

    private async Task HandleErrorAsync(XElement? onError, string source, string reason, string message, CancellationToken ct)
    {
        _ctx.LastError = new SimpleLastError(source, reason, message, _ctx.Operation != null ? "operation" : "api", _section, "", "");
        _trace.Warnings.Add($"Error in {_section}: {message}");
        Info(_section, $"Error → on-error: {reason}: {message}", "error");

        if (!_responseReady)
        {
            _ctx.MutableResponse = new GatewayResponse
            {
                StatusCode = 500,
                StatusReason = "Internal Server Error",
                MutableBody = new MessageBody(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { statusCode = 500, message = "Internal server error", activityId = _ctx.RequestId })))
            };
            _ctx.MutableResponse.MutableHeaders["Content-Type"] = new[] { "application/json" };
        }

        _section = "on-error";
        _ctx.Section = "on-error";
        if (onError == null) return;
        try
        {
            await RunChildrenAsync(onError, ct);
        }
        catch (ReturnResponseSignal)
        {
            _responseReady = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Info("on-error", $"on-error itself failed: {ex.Message}", "error");
        }
    }

    private async Task RunChildrenAsync(XElement parent, CancellationToken ct)
    {
        foreach (var child in parent.Elements().ToList())
        {
            ct.ThrowIfCancellationRequested();
            await RunPolicyAsync(child, ct);
        }
    }

    private async Task RunPolicyAsync(XElement el, CancellationToken ct)
    {
        var name = el.Name.LocalName;
        if (name == "studio-fragment")
        {
            var start = _clock.Elapsed.TotalMilliseconds;
            var entry = Begin(el, "include-fragment", $"fragment {el.Attribute("id")?.Value}");
            _depth++;
            try { await RunChildrenAsync(el, ct); }
            finally { _depth--; End(entry, start); }
            return;
        }

        var startMs = _clock.Elapsed.TotalMilliseconds;
        var info = PolicyCatalog.Get(name);
        var e = Begin(el, name, string.Empty);
        e.Support = info?.Level.ToString() ?? "Unsupported";
        try
        {
            switch (name)
            {
                case "base": break;
                case "include-fragment":
                    throw new PolicyRuntimeException(name, "FragmentNotFound", $"Policy fragment '{el.Attribute("fragment-id")?.Value}' is not in this project.");
                case "choose": await ChooseAsync(el, e, ct); break;
                case "set-variable": SetVariable(el, e); break;
                case "set-header": SetHeader(el, e, Headers()); break;
                case "set-query-parameter": SetQueryParameter(el, e); break;
                case "set-method": _ctx.MutableRequest.Method = Text(el).ToUpperInvariant(); e.Message = _ctx.MutableRequest.Method; break;
                case "rewrite-uri": RewriteUri(el, e); break;
                case "set-backend-service": SetBackendService(el, e); break;
                case "forward-request": await ForwardAsync(el, e, ct); break;
                case "set-body": SetBody(el, e); break;
                case "set-status": SetStatus(el, e); break;
                case "return-response": await ReturnResponseAsync(el, e, ct); break;
                case "mock-response": MockResponse(el, e); break;
                case "send-request": await SendRequestAsync(el, e, ct, oneWay: false); break;
                case "send-one-way-request": await SendRequestAsync(el, e, ct, oneWay: true); break;
                case "retry": await RetryAsync(el, e, ct); break;
                case "wait": _depth++; try { await RunChildrenAsync(el, ct); } finally { _depth--; } break;
                case "limit-concurrency": await LimitConcurrencyAsync(el, e, ct); break;
                case "validate-jwt": await ValidateJwtAsync(el, e, ct); break;
                case "check-header": CheckHeader(el, e); break;
                case "ip-filter": IpFilter(el, e); break;
                case "cors": Cors(el, e); break;
                case "rate-limit": RateLimit(el, e, "sub:" + (_ctx.Subscription?.Id ?? "anonymous") + ":" + (_ctx.Api?.Id ?? ""), byKey: false); break;
                case "rate-limit-by-key": RateLimit(el, e, "key:" + Attr(el, "counter-key"), byKey: true); break;
                case "quota": Quota(el, e, "sub:" + (_ctx.Subscription?.Id ?? "anonymous")); break;
                case "quota-by-key": Quota(el, e, "key:" + Attr(el, "counter-key")); break;
                case "cache-lookup-value": CacheLookupValue(el, e); break;
                case "cache-store-value": CacheStoreValue(el, e); break;
                case "cache-remove-value": _env.State.RemoveCache(Attr(el, "key")); e.Message = "removed " + Attr(el, "key"); break;
                case "cache-lookup": CacheLookup(el, e); break;
                case "cache-store": CacheStore(el, e); break;
                case "authentication-managed-identity":
                    if (el.Attribute("output-token-variable-name") == null) _inboundTokenResource = Eval(Attr(el, "resource"));
                    await ManagedIdentityAsync(el, e, Headers(), ct);
                    break;
                case "authentication-basic": AuthBasic(el, e, Headers()); break;
                case "json-to-xml": JsonToXml(el, e); break;
                case "xml-to-json": XmlToJson(el, e); break;
                case "find-and-replace": FindAndReplace(el, e); break;
                case "trace": TracePolicy(el, e); break;
                case "log-to-eventhub": e.Message = "Not sent — payload: " + Truncate(Text(el), 2000); e.Status = "skipped"; break;
                case "emit-metric":
                case "azure-openai-emit-token-metric":
                    e.Message = "Not sent — " + string.Join(", ", el.Elements("dimension").Select(d => $"{d.Attribute("name")?.Value}={Eval(d.Attribute("value")?.Value ?? "")}"));
                    e.Status = "skipped";
                    break;
                default:
                    e.Status = "warning";
                    e.Message = info == null
                        ? $"<{name}> is not an APIM policy the local gateway knows — skipped."
                        : $"<{name}> is not emulated locally ({info.Note}) — skipped. It WILL run in APIM.";
                    _trace.Warnings.Add(e.Message);
                    break;
            }
        }
        catch (ReturnResponseSignal)
        {
            End(e, startMs);
            throw;
        }
        catch (PolicyRuntimeException ex)
        {
            e.Status = "error";
            e.Message = ex.Message;
            End(e, startMs);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            e.Status = "error";
            e.Message = ex.Message;
            End(e, startMs);
            throw new PolicyRuntimeException(name, "ExpressionValueEvaluationFailure", $"<{name}>: {ex.Message}", ex);
        }
        End(e, startMs);
    }

    // ───────────────────────── control flow ─────────────────────────

    private async Task ChooseAsync(XElement el, TraceEntry e, CancellationToken ct)
    {
        var index = 0;
        foreach (var when in el.Elements("when"))
        {
            index++;
            var condition = when.Attribute("condition")?.Value ?? "false";
            var result = ToBool(Evaluate(condition));
            e.Details[$"when #{index}"] = $"{Truncate(condition, 160)} → {(result ? "true" : "false")}";
            if (result)
            {
                e.Message = $"when #{index} matched";
                _depth++;
                try { await RunChildrenAsync(when, ct); } finally { _depth--; }
                return;
            }
        }
        var otherwise = el.Element("otherwise");
        if (otherwise != null)
        {
            e.Message = "otherwise";
            _depth++;
            try { await RunChildrenAsync(otherwise, ct); } finally { _depth--; }
        }
        else
        {
            e.Message = "no branch matched";
        }
    }

    private async Task RetryAsync(XElement el, TraceEntry e, CancellationToken ct)
    {
        var count = int.Parse(Attr(el, "count"), CultureInfo.InvariantCulture);
        var interval = int.Parse(Attr(el, "interval"), CultureInfo.InvariantCulture);
        var maxInterval = int.TryParse(el.Attribute("max-interval")?.Value, out var mi) ? mi : int.MaxValue;
        var delta = int.TryParse(el.Attribute("delta")?.Value, out var d) ? d : 0;
        var firstFast = string.Equals(el.Attribute("first-fast-retry")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        var conditionText = el.Attribute("condition")?.Value ?? "false";

        for (var attempt = 0; ; attempt++)
        {
            _depth++;
            try { await RunChildrenAsync(el, ct); } finally { _depth--; }
            var retry = ToBool(Evaluate(conditionText));
            e.Details[$"attempt {attempt + 1}"] = $"condition → {retry}";
            if (!retry || attempt >= count)
            {
                e.Message = $"{attempt + 1} attempt(s)";
                return;
            }
            var wait = attempt == 0 && firstFast ? 0 : Math.Min(maxInterval, interval + delta * attempt);
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(Math.Min(wait, 30)), ct);
        }
    }

    private async Task LimitConcurrencyAsync(XElement el, TraceEntry e, CancellationToken ct)
    {
        var key = "conc:" + Attr(el, "key");
        var max = int.Parse(Attr(el, "max-count"), CultureInfo.InvariantCulture);
        if (!_env.State.TryEnter(key, max))
        {
            _ctx.MutableResponse = new GatewayResponse { StatusCode = 429, StatusReason = "Too many requests" };
            e.Message = $"limit {max} reached";
            throw new ReturnResponseSignal();
        }
        try
        {
            _depth++;
            await RunChildrenAsync(el, ct);
        }
        finally
        {
            _depth--;
            _env.State.Exit(key);
        }
    }

    // ───────────────────────── variables / headers / url ─────────────────────────

    private void SetVariable(XElement el, TraceEntry e)
    {
        var name = el.Attribute("name")?.Value ?? throw new PolicyRuntimeException("set-variable", "MissingAttribute", "set-variable requires 'name'.");
        var raw = el.Attribute("value")?.Value ?? Text(el);
        var value = Evaluate(raw);
        if (!VariableTypes.IsAllowed(value))
        {
            throw new PolicyRuntimeException("set-variable", "UnsupportedVariableType",
                $"Variable '{name}' is of type {value!.GetType().Name}, which APIM does not allow in context.Variables.");
        }
        _ctx.MutableVariables[name] = value!;
        e.Message = IsSensitiveVariable(name)
            ? $"{name} = •••• ({value?.GetType().Name ?? "null"})"
            : $"{name} = {Truncate(VariableTypes.Describe(value), 300)}";
    }

    private HeaderBag Headers() => _section == "inbound" || _section == "backend"
        ? _ctx.MutableRequest.MutableHeaders
        : _ctx.MutableResponse.MutableHeaders;

    private void SetHeader(XElement el, TraceEntry e, HeaderBag headers)
    {
        var name = Eval(Attr(el, "name"));
        var action = (el.Attribute("exists-action")?.Value ?? "override").ToLowerInvariant();
        var values = el.Elements("value").Select(v => Eval(v.Value)).ToArray();

        switch (action)
        {
            case "delete":
                headers.Remove(name);
                e.Message = $"deleted {name}";
                return;
            case "skip" when headers.ContainsKey(name):
                e.Message = $"{name} exists — skipped";
                return;
            case "append" when headers.TryGetValue(name, out var existing):
                headers[name] = existing.Concat(values).ToArray();
                break;
            default:
                headers[name] = values;
                break;
        }
        var shown = string.Join(", ", headers[name]);
        e.Message = $"{name}: {(IsSensitiveHeader(name) ? Mask(shown) : Truncate(shown, 200))} ({action})";
    }

    private void SetQueryParameter(XElement el, TraceEntry e)
    {
        var name = Eval(Attr(el, "name"));
        var action = (el.Attribute("exists-action")?.Value ?? "override").ToLowerInvariant();
        var query = _ctx.MutableRequest.MutableUrl.QueryValues;
        var values = el.Elements("value").Select(v => Eval(v.Value)).ToArray();
        switch (action)
        {
            case "delete": query.Remove(name); e.Message = $"deleted {name}"; return;
            case "skip" when query.ContainsKey(name): e.Message = $"{name} exists — skipped"; return;
            case "append" when query.TryGetValue(name, out var existing): query[name] = existing.Concat(values).ToArray(); break;
            default: query[name] = values; break;
        }
        e.Message = $"{name}={string.Join(",", query[name])}";
    }

    private static readonly Regex TemplateParam = new(@"\{([A-Za-z0-9_\-*]+)\}", RegexOptions.Compiled);

    private void RewriteUri(XElement el, TraceEntry e)
    {
        var template = Eval(Attr(el, "template"));
        var copyUnmatched = !string.Equals(el.Attribute("copy-unmatched-params")?.Value, "false", StringComparison.OrdinalIgnoreCase);
        var matched = _ctx.MutableRequest.MutableMatchedParameters;
        var query = _ctx.MutableRequest.MutableUrl.QueryValues;

        var pathPart = template;
        var queryPart = string.Empty;
        var q = template.IndexOf('?');
        if (q >= 0)
        {
            pathPart = template[..q];
            queryPart = template[(q + 1)..];
        }

        var consumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Fill(Match m)
        {
            var key = m.Groups[1].Value.TrimEnd('*');
            consumed.Add(key);
            if (matched.TryGetValue(key, out var v)) return v;
            if (query.TryGetValue(key, out var qv)) return string.Join(",", qv);
            return string.Empty;
        }

        var newPath = TemplateParam.Replace(pathPart, Fill);
        var newQuery = new HeaderBag();
        foreach (var pair in queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            var k = idx < 0 ? pair : pair[..idx];
            var v = idx < 0 ? string.Empty : TemplateParam.Replace(pair[(idx + 1)..], Fill);
            newQuery[k] = new[] { v };
        }
        if (copyUnmatched)
        {
            foreach (var (k, v) in query)
            {
                if (!consumed.Contains(k) && !newQuery.ContainsKey(k)) newQuery[k] = v;
            }
        }

        _ctx.MutableRequest.MutableUrl.Path = newPath.StartsWith('/') ? newPath : "/" + newPath;
        _ctx.MutableRequest.MutableUrl.QueryValues = newQuery;
        _ctx.MutableRequest.MutableUrl.Path = _ctx.MutableRequest.MutableUrl.Path;
        e.Message = $"→ {_ctx.MutableRequest.MutableUrl.Path}{_ctx.MutableRequest.MutableUrl.QueryString}";
    }

    private string? _backendBaseUrl;
    private string? _backendId;

    private void SetBackendService(XElement el, TraceEntry e)
    {
        var backendId = el.Attribute("backend-id")?.Value;
        var baseUrl = el.Attribute("base-url")?.Value;
        if (!string.IsNullOrEmpty(backendId))
        {
            backendId = Eval(backendId);
            if (!_env.BackendUrls.TryGetValue(backendId, out var url) || string.IsNullOrWhiteSpace(url))
            {
                throw new PolicyRuntimeException("set-backend-service", "BackendNotFound",
                    $"Backend '{backendId}' has no URL. Set it under Gateway → Backends (its value comes from the environment's configuration YAML in the pipeline).");
            }
            _backendId = backendId;
            _backendBaseUrl = url;
            e.Message = $"backend-id {backendId} → {url}";
        }
        else if (!string.IsNullOrEmpty(baseUrl))
        {
            _backendBaseUrl = Eval(baseUrl);
            _backendId = null;
            e.Message = $"base-url {_backendBaseUrl}";
        }
    }

    // ───────────────────────── backend ─────────────────────────

    private async Task ForwardAsync(XElement el, TraceEntry e, CancellationToken ct)
    {
        var timeout = int.TryParse(el.Attribute("timeout")?.Value, out var t) ? t : 300;
        var follow = string.Equals(el.Attribute("follow-redirects")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        var baseUrl = _backendBaseUrl ?? _ctx.Api?.ServiceUrl?.ToString() ?? _env.ServiceUrlFallback;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new PolicyRuntimeException("forward-request", "BackendUrlMissing",
                "No backend URL: the API has no serviceUrl and no set-backend-service ran. Set the API's Web service URL or a backend override.");
        }

        var target = CombineUrl(baseUrl, _ctx.MutableRequest.MutableUrl.Path, _ctx.MutableRequest.MutableUrl.QueryString);
        if (_inboundTokenResource != null && Uri.TryCreate(target, UriKind.Absolute, out var forwardUri))
        {
            EnsureTokenDestinationAllowed(_inboundTokenResource, forwardUri, "forward-request");
        }
        using var request = BuildHttpRequest(_ctx.MutableRequest.Method, target, _ctx.MutableRequest.MutableHeaders, _ctx.MutableRequest.MutableBody);

        var snapshot = new HttpSnapshot { Method = request.Method.Method, Url = target, Headers = Flatten(_ctx.MutableRequest.MutableHeaders), Body = Truncate(_ctx.MutableRequest.MutableBody.Text, 20000) };
        _trace.OutboundCalls.Add(snapshot);

        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeout));
        HttpResponseMessage response;
        try
        {
            response = await SendAsync(request, follow, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PolicyRuntimeException("forward-request", "Timeout", $"Backend did not respond within {timeout}s ({target}).");
        }
        catch (HttpRequestException ex)
        {
            throw new PolicyRuntimeException("forward-request", "BackendConnectionFailure", $"Could not reach {target}: {ex.Message}");
        }

        _ctx.MutableResponse = await ToGatewayResponse(response, ct);
        response.Dispose();
        snapshot.StatusCode = _ctx.MutableResponse.StatusCode;
        snapshot.StatusReason = _ctx.MutableResponse.StatusReason;
        snapshot.DurationMs = sw.Elapsed.TotalMilliseconds;
        _forwarded = true;

        e.Message = $"{request.Method} {target} → {_ctx.MutableResponse.StatusCode} in {sw.ElapsedMilliseconds} ms";
        e.Details["backend"] = _backendId ?? baseUrl;

        if (string.Equals(el.Attribute("fail-on-error-status-code")?.Value, "true", StringComparison.OrdinalIgnoreCase) && _ctx.MutableResponse.StatusCode >= 400)
        {
            throw new PolicyRuntimeException("forward-request", "BackendError", $"Backend returned {_ctx.MutableResponse.StatusCode}.");
        }
    }

    private async Task SendRequestAsync(XElement el, TraceEntry e, CancellationToken ct, bool oneWay)
    {
        var mode = el.Attribute("mode")?.Value ?? "new";
        var variable = el.Attribute("response-variable-name")?.Value;
        var timeout = int.TryParse(Eval(el.Attribute("timeout")?.Value ?? "60"), out var t) ? t : 60;
        var ignoreError = string.Equals(el.Attribute("ignore-error")?.Value, "true", StringComparison.OrdinalIgnoreCase);

        var headers = mode == "copy" ? _ctx.MutableRequest.MutableHeaders.Clone() : new HeaderBag();
        var method = mode == "copy" ? _ctx.MutableRequest.Method : "GET";
        var url = mode == "copy" ? _ctx.MutableRequest.MutableUrl.ToString() : string.Empty;
        var body = mode == "copy" ? new MessageBody(_ctx.MutableRequest.MutableBody.Bytes) : new MessageBody(null);
        XElement? managedIdentity = null;

        foreach (var child in el.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "set-url": url = Eval(Text(child)); break;
                case "set-method": method = Eval(Text(child)).ToUpperInvariant(); break;
                case "set-header": SetHeader(child, new TraceEntry(), headers); break;
                case "set-body": body = new MessageBody(Encoding.UTF8.GetBytes(Eval(Text(child)))); break;
                case "authentication-managed-identity": managedIdentity = child; break;
                case "authentication-basic": AuthBasic(child, e, headers); break;
                case "authentication-certificate":
                    throw new PolicyRuntimeException("send-request", "Unsupported", "authentication-certificate is not available in the local gateway.");
            }
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var targetUri))
        {
            throw new PolicyRuntimeException("send-request", "InvalidUrl", $"send-request URL is not absolute: '{url}'.");
        }

        if (managedIdentity != null)
        {
            var resource = Eval(Attr(managedIdentity, "resource"));
            EnsureTokenDestinationAllowed(resource, targetUri, "send-request");
            await ManagedIdentityAsync(managedIdentity, e, headers, ct);
        }

        using var request = BuildHttpRequest(method, url, headers, body);
        var snapshot = new HttpSnapshot { Method = method, Url = RedactUrl(url), Headers = Flatten(headers), Body = Truncate(RedactBody(body.Text), 4000) };
        _trace.OutboundCalls.Add(snapshot);
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeout));

        try
        {
            using var response = await SendAsync(request, followRedirects: true, cts.Token);
            var gw = await ToGatewayResponse(response, ct);
            snapshot.StatusCode = gw.StatusCode;
            snapshot.DurationMs = sw.Elapsed.TotalMilliseconds;
            if (!oneWay && !string.IsNullOrEmpty(variable)) _ctx.MutableVariables[variable] = gw;
            e.Message = $"{method} {RedactUrl(url)} → {gw.StatusCode} in {sw.ElapsedMilliseconds} ms" + (variable != null ? $" → {variable}" : "");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            snapshot.DurationMs = sw.Elapsed.TotalMilliseconds;
            var message = ex is OperationCanceledException ? $"timed out after {timeout}s" : ex.Message;
            if (!ignoreError)
            {
                throw new PolicyRuntimeException("send-request", ex is OperationCanceledException ? "Timeout" : "ConnectionFailure", $"send-request to {RedactUrl(url)} failed: {message}");
            }
            if (!oneWay && !string.IsNullOrEmpty(variable)) _ctx.MutableVariables[variable] = null!;
            e.Status = "warning";
            e.Message = $"{method} {RedactUrl(url)} failed ({message}); ignore-error=true so {variable ?? "response"} is null";
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, bool followRedirects, CancellationToken ct)
    {
        var response = await _env.Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        var hops = 0;
        while (followRedirects && hops++ < 5 && (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location != null)
        {
            var next = response.Headers.Location.IsAbsoluteUri ? response.Headers.Location : new Uri(request.RequestUri!, response.Headers.Location);
            response.Dispose();
            using var redirect = new HttpRequestMessage(HttpMethod.Get, next);
            response = await _env.Http.SendAsync(redirect, HttpCompletionOption.ResponseContentRead, ct);
        }
        return response;
    }

    private static readonly HashSet<string> ContentHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content-Type", "Content-Length", "Content-Encoding", "Content-Language", "Content-Disposition", "Content-MD5", "Content-Range", "Expires", "Last-Modified", "Allow"
    };

    private static readonly HashSet<string> HopByHop = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Connection", "Keep-Alive", "Transfer-Encoding", "TE", "Trailer", "Upgrade", "Proxy-Connection", "Content-Length"
    };

    private static HttpRequestMessage BuildHttpRequest(string method, string url, HeaderBag headers, MessageBody body)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        var bytes = body.Bytes;
        var hasBody = bytes.Length > 0 && method is not "GET" and not "HEAD";
        if (hasBody) request.Content = new ByteArrayContent(bytes);

        foreach (var (k, v) in headers)
        {
            if (HopByHop.Contains(k)) continue;
            if (ContentHeaders.Contains(k))
            {
                if (request.Content != null) request.Content.Headers.TryAddWithoutValidation(k, v);
                continue;
            }
            request.Headers.TryAddWithoutValidation(k, v);
        }
        return request;
    }

    private static async Task<GatewayResponse> ToGatewayResponse(HttpResponseMessage response, CancellationToken ct)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var gw = new GatewayResponse
        {
            StatusCode = (int)response.StatusCode,
            StatusReason = response.ReasonPhrase ?? response.StatusCode.ToString(),
            MutableBody = new MessageBody(bytes, response.Content.Headers.ContentType?.ToString())
        };
        foreach (var h in response.Headers) gw.MutableHeaders[h.Key] = h.Value.ToArray();
        foreach (var h in response.Content.Headers)
        {
            if (h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            gw.MutableHeaders[h.Key] = h.Value.ToArray();
        }
        gw.MutableHeaders.Remove("Transfer-Encoding");
        return gw;
    }

    // ───────────────────────── body / response ─────────────────────────

    private MessageBody CurrentBody() => _section == "inbound" || _section == "backend"
        ? _ctx.MutableRequest.MutableBody
        : _ctx.MutableResponse.MutableBody;

    private void SetBody(XElement el, TraceEntry e) => SetBodyOn(el, e, CurrentBody());

    private void SetBodyOn(XElement el, TraceEntry e, MessageBody target)
    {
        var template = el.Attribute("template")?.Value;
        string result;
        if (string.Equals(template, "liquid", StringComparison.OrdinalIgnoreCase))
        {
            // APIM renders liquid against the message's current (unconsumed) body
            var source = new MessageBody(target.Bytes);
            result = LiquidRenderer.Render(InnerRaw(el), _ctx, source);
            e.Details["template"] = "liquid";
        }
        else
        {
            result = Eval(InnerRaw(el));
        }
        target.Replace(result);
        e.Message = Truncate(result.Trim(), 300);
    }

    private void SetStatus(XElement el, TraceEntry e)
    {
        var code = int.Parse(Eval(Attr(el, "code")), CultureInfo.InvariantCulture);
        var reason = Eval(el.Attribute("reason")?.Value ?? ((HttpStatusCode)code).ToString());
        _ctx.MutableResponse.StatusCode = code;
        _ctx.MutableResponse.StatusReason = reason;
        e.Message = $"{code} {reason}";
    }

    private async Task ReturnResponseAsync(XElement el, TraceEntry e, CancellationToken ct)
    {
        var varName = el.Attribute("response-variable-name")?.Value;
        GatewayResponse response;
        if (!string.IsNullOrEmpty(varName) && _ctx.Variables.TryGetValue(varName, out var existing) && existing is GatewayResponse r)
        {
            response = new GatewayResponse { StatusCode = r.StatusCode, StatusReason = r.StatusReason, MutableHeaders = r.MutableHeaders.Clone(), MutableBody = new MessageBody(r.MutableBody.Bytes) };
        }
        else
        {
            response = new GatewayResponse { StatusCode = 200, StatusReason = "OK" };
        }

        var previousSection = _section;
        _ctx.MutableResponse = response;
        foreach (var child in el.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "set-status": SetStatus(child, new TraceEntry()); break;
                case "set-header": SetHeader(child, new TraceEntry(), response.MutableHeaders); break;
                case "set-body": SetBodyOn(child, new TraceEntry(), response.MutableBody); break;
            }
        }
        _section = previousSection;
        e.Message = $"{response.StatusCode} {response.StatusReason} · {Truncate(response.MutableBody.Text.Trim(), 200)}";
        await Task.CompletedTask;
        throw new ReturnResponseSignal();
    }

    private void MockResponse(XElement el, TraceEntry e)
    {
        var code = int.TryParse(el.Attribute("status-code")?.Value, out var c) ? c : 200;
        var contentType = el.Attribute("content-type")?.Value ?? "application/json";
        _ctx.MutableResponse = new GatewayResponse
        {
            StatusCode = code,
            StatusReason = ((HttpStatusCode)code).ToString(),
            MutableBody = new MessageBody(Encoding.UTF8.GetBytes(_env.MockExample ?? string.Empty))
        };
        _ctx.MutableResponse.MutableHeaders["Content-Type"] = new[] { contentType };
        e.Message = $"{code} {contentType}" + (_env.MockExample == null ? " (no OpenAPI example — empty body)" : " (OpenAPI example)");
        throw new ReturnResponseSignal();
    }

    // ───────────────────────── security ─────────────────────────

    private async Task ValidateJwtAsync(XElement el, TraceEntry e, CancellationToken ct)
    {
        var headerName = el.Attribute("header-name")?.Value;
        var queryName = el.Attribute("query-parameter-name")?.Value;
        var tokenValue = el.Attribute("token-value")?.Value;
        var failCode = int.TryParse(el.Attribute("failed-validation-httpcode")?.Value, out var fc) ? fc : 401;
        var failMessage = el.Attribute("failed-validation-error-message")?.Value ?? "Unauthorized. Access token is missing or invalid.";
        var outputVar = el.Attribute("output-token-variable-name")?.Value;
        var requireExp = !string.Equals(el.Attribute("require-expiration-time")?.Value, "false", StringComparison.OrdinalIgnoreCase);
        var requireSigned = !string.Equals(el.Attribute("require-signed-tokens")?.Value, "false", StringComparison.OrdinalIgnoreCase);
        var requireScheme = el.Attribute("require-scheme")?.Value;
        var clockSkew = int.TryParse(el.Attribute("clock-skew")?.Value, out var cs) ? cs : 0;

        string? raw = null;
        if (!string.IsNullOrEmpty(tokenValue)) raw = Eval(tokenValue);
        else if (!string.IsNullOrEmpty(headerName)) raw = _ctx.Request.Headers.GetValueOrDefault(headerName, null!);
        else if (!string.IsNullOrEmpty(queryName)) raw = _ctx.Request.Url.Query.GetValueOrDefault(queryName, null!);

        void Fail(string why)
        {
            e.Status = "error";
            e.Message = $"{failCode}: {why}";
            e.Details["reason"] = why;
            _ctx.MutableResponse = new GatewayResponse
            {
                StatusCode = failCode,
                StatusReason = ((HttpStatusCode)failCode).ToString(),
                MutableBody = new MessageBody(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { statusCode = failCode, message = failMessage })))
            };
            _ctx.MutableResponse.MutableHeaders["Content-Type"] = new[] { "application/json" };
            throw new ReturnResponseSignal();
        }

        if (string.IsNullOrWhiteSpace(raw)) Fail("token not present");
        var token = raw!.Trim();
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = token[7..].Trim();
        else if (!string.IsNullOrEmpty(requireScheme) && !string.IsNullOrEmpty(headerName)) Fail($"scheme '{requireScheme}' required");

        var parameters = new TokenValidationParameters
        {
            RequireExpirationTime = requireExp,
            RequireSignedTokens = requireSigned,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(clockSkew),
            ValidateIssuerSigningKey = requireSigned
        };

        var audiences = el.Element("audiences")?.Elements("audience").Select(a => Eval(a.Value)).ToList() ?? new();
        var issuers = el.Element("issuers")?.Elements("issuer").Select(i => Eval(i.Value)).ToList() ?? new();
        parameters.ValidateAudience = audiences.Count > 0;
        parameters.ValidAudiences = audiences;
        parameters.ValidateIssuer = issuers.Count > 0;
        parameters.ValidIssuers = issuers;

        var keys = new List<SecurityKey>();
        foreach (var oidc in el.Elements("openid-config"))
        {
            var url = Eval(oidc.Attribute("url")?.Value ?? "");
            if (url.Contains("{{")) Fail($"openid-config url has an unset named value: {url}");
            try
            {
                var config = await GetOidcAsync(url, ct);
                keys.AddRange(config.SigningKeys);
                if (issuers.Count == 0 && !string.IsNullOrEmpty(config.Issuer))
                {
                    parameters.ValidateIssuer = true;
                    parameters.ValidIssuers = new[] { config.Issuer };
                }
                e.Details["openid-config"] = $"{url} ({config.SigningKeys.Count} keys)";
            }
            catch (Exception ex)
            {
                throw new PolicyRuntimeException("validate-jwt", "OpenIdConfigFailure", $"Could not load OpenID config {url}: {ex.Message}");
            }
        }
        foreach (var key in el.Element("issuer-signing-keys")?.Elements("key") ?? Enumerable.Empty<XElement>())
        {
            var value = Eval(key.Value);
            if (!string.IsNullOrWhiteSpace(value)) keys.Add(new SymmetricSecurityKey(Convert.FromBase64String(value)));
        }
        parameters.IssuerSigningKeys = keys;

        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler { MapInboundClaims = false };
        System.IdentityModel.Tokens.Jwt.JwtSecurityToken jwt;
        try
        {
            handler.ValidateToken(token, parameters, out var validated);
            jwt = (System.IdentityModel.Tokens.Jwt.JwtSecurityToken)validated;
        }
        catch (Exception ex)
        {
            Fail(ex.GetType().Name.Replace("SecurityToken", "").Replace("Exception", "") + ": " + FirstLine(ex.Message));
            return;
        }

        var claims = jwt.Claims.GroupBy(c => c.Type).ToDictionary(g => g.Key, g => g.Select(c => c.Value).ToArray());
        var required = el.Element("required-claims");
        foreach (var claim in required?.Elements("claim") ?? Enumerable.Empty<XElement>())
        {
            var name = claim.Attribute("name")?.Value ?? "";
            var match = claim.Attribute("match")?.Value ?? "all";
            var separator = claim.Attribute("separator")?.Value;
            var expected = claim.Elements("value").Select(v => Eval(v.Value)).ToList();
            if (!claims.TryGetValue(name, out var actual)) Fail($"required claim '{name}' missing");
            var actualValues = separator == null ? actual! : actual!.SelectMany(v => v.Split(separator)).ToArray();
            if (expected.Count > 0)
            {
                var ok = match == "any" ? expected.Any(actualValues.Contains) : expected.All(actualValues.Contains);
                if (!ok) Fail($"claim '{name}' does not match");
            }
        }

        var result = JwtFactory.FromToken(jwt, token);
        if (!string.IsNullOrEmpty(outputVar)) _ctx.MutableVariables[outputVar] = result;
        e.Message = $"valid — sub={result.Subject}, iss={result.Issuer}" + (outputVar != null ? $" → {outputVar}" : "");
    }

    private static async Task<OpenIdConnectConfiguration> GetOidcAsync(string url, CancellationToken ct)
    {
        ConfigurationManager<OpenIdConnectConfiguration> manager;
        lock (OidcCache)
        {
            if (!OidcCache.TryGetValue(url, out manager!))
            {
                manager = new ConfigurationManager<OpenIdConnectConfiguration>(url, new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = url.StartsWith("https", StringComparison.OrdinalIgnoreCase) });
                OidcCache[url] = manager;
            }
        }
        return await manager.GetConfigurationAsync(ct);
    }

    private void CheckHeader(XElement el, TraceEntry e)
    {
        var name = Attr(el, "name");
        var code = int.Parse(Attr(el, "failed-check-httpcode"), CultureInfo.InvariantCulture);
        var message = Attr(el, "failed-check-error-message");
        var ignoreCase = string.Equals(el.Attribute("ignore-case")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        var expected = el.Elements("value").Select(v => Eval(v.Value)).ToList();
        var present = _ctx.Request.Headers.TryGetValue(name, out var values);
        var ok = present && (expected.Count == 0 || values!.Any(v => expected.Any(x => string.Equals(x, v, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))));
        if (ok)
        {
            e.Message = $"{name} ok";
            return;
        }
        e.Status = "error";
        e.Message = $"{code}: {message}";
        _ctx.MutableResponse = new GatewayResponse { StatusCode = code, StatusReason = message, MutableBody = new MessageBody(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { statusCode = code, message }))) };
        throw new ReturnResponseSignal();
    }

    private void IpFilter(XElement el, TraceEntry e)
    {
        var action = Attr(el, "action");
        var ip = IPAddress.Parse(_ctx.Request.IpAddress);
        var matches = el.Elements("address").Any(a => IPAddress.TryParse(Eval(a.Value), out var x) && x.Equals(ip))
                      || el.Elements("address-range").Any(r => InRange(ip, r.Attribute("from")?.Value, r.Attribute("to")?.Value));
        var allowed = action == "allow" ? matches : !matches;
        if (allowed)
        {
            e.Message = $"{ip} allowed";
            return;
        }
        e.Status = "error";
        e.Message = $"403: {ip} blocked";
        _ctx.MutableResponse = new GatewayResponse { StatusCode = 403, StatusReason = "Forbidden", MutableBody = new MessageBody(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { statusCode = 403, message = $"Forbidden. Caller IP address {ip} is not allowed." }))) };
        throw new ReturnResponseSignal();
    }

    private static bool InRange(IPAddress ip, string? from, string? to)
    {
        if (!IPAddress.TryParse(from, out var f) || !IPAddress.TryParse(to, out var t)) return false;
        var b = ip.GetAddressBytes(); var fb = f.GetAddressBytes(); var tb = t.GetAddressBytes();
        if (b.Length != fb.Length) return false;
        var x = new System.Numerics.BigInteger(b.Reverse().Append((byte)0).ToArray());
        return x >= new System.Numerics.BigInteger(fb.Reverse().Append((byte)0).ToArray()) && x <= new System.Numerics.BigInteger(tb.Reverse().Append((byte)0).ToArray());
    }

    private void Cors(XElement el, TraceEntry e)
    {
        var origin = _ctx.Request.Headers.GetValueOrDefault("Origin", null!);
        if (string.IsNullOrEmpty(origin))
        {
            e.Message = "no Origin header — not a CORS request";
            return;
        }
        var origins = el.Element("allowed-origins")?.Elements("origin").Select(o => o.Value.Trim()).ToList() ?? new();
        var allowed = origins.Contains("*") || origins.Any(o => string.Equals(o, origin, StringComparison.OrdinalIgnoreCase));
        var credentials = string.Equals(el.Attribute("allow-credentials")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        var methods = el.Element("allowed-methods")?.Elements("method").Select(m => m.Value.Trim()).ToList() ?? new() { "GET", "POST" };
        var headers = el.Element("allowed-headers")?.Elements("header").Select(h => h.Value.Trim()).ToList() ?? new();
        var expose = el.Element("expose-headers")?.Elements("header").Select(h => h.Value.Trim()).ToList() ?? new();
        var maxAge = el.Element("allowed-methods")?.Attribute("preflight-result-max-age")?.Value;
        var preflight = _ctx.Request.Method == "OPTIONS" && _ctx.Request.Headers.ContainsKey("Access-Control-Request-Method");

        var cors = new HeaderBag();
        if (allowed)
        {
            cors["Access-Control-Allow-Origin"] = new[] { origins.Contains("*") && !credentials ? "*" : origin };
            if (credentials) cors["Access-Control-Allow-Credentials"] = new[] { "true" };
            if (expose.Count > 0) cors["Access-Control-Expose-Headers"] = new[] { string.Join(",", expose) };
        }

        if (preflight)
        {
            var response = new GatewayResponse { StatusCode = allowed ? 200 : 403, StatusReason = allowed ? "OK" : "Forbidden" };
            foreach (var (k, v) in cors) response.MutableHeaders[k] = v;
            if (allowed)
            {
                response.MutableHeaders["Access-Control-Allow-Methods"] = new[] { methods.Contains("*") ? _ctx.Request.Headers.GetValueOrDefault("Access-Control-Request-Method", "*") : string.Join(",", methods) };
                response.MutableHeaders["Access-Control-Allow-Headers"] = new[] { headers.Contains("*") ? _ctx.Request.Headers.GetValueOrDefault("Access-Control-Request-Headers", "*") : string.Join(",", headers) };
                if (maxAge != null) response.MutableHeaders["Access-Control-Max-Age"] = new[] { maxAge };
            }
            _ctx.MutableResponse = response;
            e.Message = $"preflight from {origin} → {(allowed ? "allowed" : "rejected")}";
            throw new ReturnResponseSignal();
        }

        _pendingCorsHeaders = cors;
        e.Message = $"{origin} → {(allowed ? "allowed" : "not allowed (no CORS headers added)")}";
    }

    private HeaderBag? _pendingCorsHeaders;

    public void ApplyPendingCors()
    {
        if (_pendingCorsHeaders == null) return;
        foreach (var (k, v) in _pendingCorsHeaders) _ctx.MutableResponse.MutableHeaders[k] = v;
    }

    private void RateLimit(XElement el, TraceEntry e, string key, bool byKey)
    {
        var calls = long.Parse(Eval(Attr(el, "calls")), CultureInfo.InvariantCulture);
        var period = int.Parse(Eval(Attr(el, "renewal-period")), CultureInfo.InvariantCulture);
        if (byKey) key = "key:" + Eval(Attr(el, "counter-key"));
        var increment = el.Attribute("increment-condition") is { } ic && !ToBool(Evaluate(ic.Value)) ? 0 : 1;
        var (count, retry) = _env.State.Hit(key, period, increment);
        e.Details["counter"] = key;
        if (count <= calls)
        {
            e.Message = $"{count}/{calls} in {period}s";
            if (el.Attribute("remaining-calls-variable-name")?.Value is { } rv) _ctx.MutableVariables[rv] = (int)(calls - count);
            return;
        }
        e.Status = "error";
        e.Message = $"429 — {count}/{calls} in {period}s, retry after {retry}s";
        _ctx.MutableResponse = new GatewayResponse
        {
            StatusCode = 429, StatusReason = "Too Many Requests",
            MutableBody = new MessageBody(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { statusCode = 429, message = $"Rate limit is exceeded. Try again in {retry} seconds." })))
        };
        _ctx.MutableResponse.MutableHeaders["Retry-After"] = new[] { retry.ToString(CultureInfo.InvariantCulture) };
        _ctx.MutableResponse.MutableHeaders["Content-Type"] = new[] { "application/json" };
        throw new ReturnResponseSignal();
    }

    private void Quota(XElement el, TraceEntry e, string key)
    {
        var calls = long.TryParse(el.Attribute("calls")?.Value, out var c) ? c : long.MaxValue;
        var period = int.Parse(Eval(Attr(el, "renewal-period")), CultureInfo.InvariantCulture);
        if (el.Attribute("counter-key") != null) key = "quota:" + Eval(Attr(el, "counter-key"));
        var (count, retry) = _env.State.Hit("quota:" + key, period);
        if (count <= calls)
        {
            e.Message = $"{count}/{calls} in {period}s";
            return;
        }
        e.Status = "error";
        e.Message = "403 — quota exceeded";
        _ctx.MutableResponse = new GatewayResponse { StatusCode = 403, StatusReason = "Out of call volume quota", MutableBody = new MessageBody(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { statusCode = 403, message = $"Out of call volume quota. Quota will be replenished in {TimeSpan.FromSeconds(retry)}." }))) };
        throw new ReturnResponseSignal();
    }

    private void CacheLookupValue(XElement el, TraceEntry e)
    {
        var key = Eval(Attr(el, "key"));
        var variable = Attr(el, "variable-name");
        if (_env.State.TryGetCache("v:" + key, out var value))
        {
            _ctx.MutableVariables[variable] = value!;
            e.Message = $"hit {key} → {variable}";
        }
        else if (el.Attribute("default-value") is { } def)
        {
            _ctx.MutableVariables[variable] = Evaluate(def.Value)!;
            e.Message = $"miss {key} → default";
        }
        else
        {
            e.Message = $"miss {key}";
        }
    }

    private void CacheStoreValue(XElement el, TraceEntry e)
    {
        var key = Eval(Attr(el, "key"));
        var value = Evaluate(Attr(el, "value"));
        var duration = Convert.ToInt32(Evaluate(Attr(el, "duration")), CultureInfo.InvariantCulture);
        if (value != null) _env.State.SetCache("v:" + key, value, TimeSpan.FromSeconds(duration));
        e.Message = $"stored {key} for {duration}s";
    }

    private string ResponseCacheKey() => "r:" + _ctx.Request.Method + ":" + _ctx.Request.OriginalUrl;

    private void CacheLookup(XElement el, TraceEntry e)
    {
        if (_ctx.Request.Method != "GET")
        {
            e.Message = "only GET is cached";
            return;
        }
        if (_env.State.TryGetCache(ResponseCacheKey(), out var cached) && cached is GatewayResponse r)
        {
            _ctx.MutableResponse = new GatewayResponse { StatusCode = r.StatusCode, StatusReason = r.StatusReason, MutableHeaders = r.MutableHeaders.Clone(), MutableBody = new MessageBody(r.MutableBody.Bytes) };
            e.Message = "hit — served from local cache";
            throw new ReturnResponseSignal();
        }
        e.Message = "miss";
        _wantsResponseCache = true;
    }

    private bool _wantsResponseCache;

    private void CacheStore(XElement el, TraceEntry e)
    {
        if (!_wantsResponseCache || _ctx.Response.StatusCode != 200)
        {
            e.Message = "not stored (no prior cache-lookup miss, or status != 200)";
            return;
        }
        var duration = int.Parse(Eval(Attr(el, "duration")), CultureInfo.InvariantCulture);
        var r = _ctx.MutableResponse;
        _env.State.SetCache(ResponseCacheKey(), new GatewayResponse { StatusCode = r.StatusCode, StatusReason = r.StatusReason, MutableHeaders = r.MutableHeaders.Clone(), MutableBody = new MessageBody(r.MutableBody.Bytes) }, TimeSpan.FromSeconds(duration));
        e.Message = $"stored for {duration}s";
    }

    private async Task ManagedIdentityAsync(XElement el, TraceEntry e, HeaderBag headers, CancellationToken ct)
    {
        var resource = Eval(Attr(el, "resource"));
        var outputVar = el.Attribute("output-token-variable-name")?.Value;
        var ignoreError = string.Equals(el.Attribute("ignore-error")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        if (!_env.AllowManagedIdentity)
        {
            throw new PolicyRuntimeException("authentication-managed-identity", "Disabled", "Managed identity emulation is turned off in gateway settings.");
        }
        try
        {
            var scope = resource.TrimEnd('/') + "/.default";
            var token = _env.ManagedIdentityToken != null
                ? await _env.ManagedIdentityToken(scope, ct)
                : (await Credential.GetTokenAsync(new TokenRequestContext(new[] { scope }), ct)).Token;
            if (!string.IsNullOrEmpty(outputVar)) _ctx.MutableVariables[outputVar] = token;
            else headers["Authorization"] = new[] { "Bearer " + token };
            e.Status = "ok";
            e.Message = $"token for {resource} from your signed-in identity (emulated — APIM uses its managed identity)";
            e.Details["identity"] = "DefaultAzureCredential (az login / VS / env)";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (ignoreError)
            {
                e.Status = "warning";
                e.Message = $"no token ({FirstLine(ex.Message)}) — ignore-error=true";
                return;
            }
            throw new PolicyRuntimeException("authentication-managed-identity", "TokenAcquisitionFailure",
                $"Could not get a token for {resource} as your signed-in identity: {FirstLine(ex.Message)}. Run 'az login', and make sure your account has the access the APIM managed identity has.");
        }
    }

    private string? _inboundTokenResource;

    /// <summary>
    /// The emulated managed-identity token is the DEVELOPER'S Azure token. Only let it leave this
    /// machine for a destination that the token was meant for: loopback (local mocks), the resource's
    /// own domain (vault.azure.net → *.vault.azure.net), or one of the project's configured backends.
    /// Anything else (e.g. a mis-set named value) fails the policy instead of leaking the token.
    /// </summary>
    private void EnsureTokenDestinationAllowed(string resource, Uri target, string policy)
    {
        var host = target.Host.ToLowerInvariant();
        if (target.IsLoopback) return;

        var resourceHost = Uri.TryCreate(resource, UriKind.Absolute, out var r) && r.Scheme is "https" or "http" ? r.Host.ToLowerInvariant() : null;
        var allowedSuffixes = new List<string>();
        if (resourceHost != null)
        {
            allowedSuffixes.Add(resourceHost);
            allowedSuffixes.AddRange(resourceHost switch
            {
                "vault.azure.net" => new[] { "vault.azure.net" },
                "storage.azure.com" => new[] { "blob.core.windows.net", "queue.core.windows.net", "table.core.windows.net", "file.core.windows.net", "dfs.core.windows.net" },
                "database.windows.net" => new[] { "database.windows.net" },
                "servicebus.azure.net" => new[] { "servicebus.windows.net" },
                "eventhubs.azure.net" => new[] { "servicebus.windows.net" },
                "cognitiveservices.azure.com" => new[] { "cognitiveservices.azure.com", "openai.azure.com" },
                _ => Array.Empty<string>()
            });
        }
        if (allowedSuffixes.Any(sfx => host == sfx || host.EndsWith("." + sfx, StringComparison.Ordinal))) return;

        var backendHosts = _env.BackendUrls.Values
            .Append(_env.ServiceUrlFallback ?? string.Empty)
            .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var b) ? b.Host.ToLowerInvariant() : null)
            .Where(h => h != null);
        if (backendHosts.Contains(host)) return;

        throw new PolicyRuntimeException(policy, "TokenDestinationBlocked",
            $"Blocked: the emulated managed-identity token for '{resource}' is YOUR Azure sign-in token and would be sent to '{host}', " +
            "which is not loopback, not that resource's domain, and not one of this project's backends. Check the named values that build this URL.");
    }

    private void AuthBasic(XElement el, TraceEntry e, HeaderBag headers)
    {
        var user = Eval(Attr(el, "username"));
        var pass = Eval(Attr(el, "password"));
        headers["Authorization"] = new[] { "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}")) };
        e.Message = $"Basic auth as {user}";
    }

    // ───────────────────────── transformation ─────────────────────────

    private void JsonToXml(XElement el, TraceEntry e)
    {
        var body = CurrentBody();
        var apply = el.Attribute("apply")?.Value ?? "always";
        if (apply == "content-type-json" && !(ContentType()?.Contains("json") ?? false))
        {
            e.Message = "content type is not JSON — skipped";
            return;
        }
        var json = body.Text;
        var doc = JsonConvert.DeserializeXNode(json.TrimStart().StartsWith('[') ? $"{{\"Array\":{json}}}" : json, "Document");
        body.Replace(doc!.ToString(SaveOptions.DisableFormatting));
        Headers()["Content-Type"] = new[] { "application/xml" };
        e.Message = Truncate(body.Text, 200);
    }

    private void XmlToJson(XElement el, TraceEntry e)
    {
        var body = CurrentBody();
        var apply = el.Attribute("apply")?.Value ?? "always";
        if (apply == "content-type-xml" && !(ContentType()?.Contains("xml") ?? false))
        {
            e.Message = "content type is not XML — skipped";
            return;
        }
        var doc = XDocument.Parse(body.Text);
        body.Replace(JsonConvert.SerializeXNode(doc, Newtonsoft.Json.Formatting.None, omitRootObject: el.Attribute("kind")?.Value == "javascript-friendly"));
        Headers()["Content-Type"] = new[] { "application/json" };
        e.Message = Truncate(body.Text, 200);
    }

    private void FindAndReplace(XElement el, TraceEntry e)
    {
        var body = CurrentBody();
        var from = Eval(Attr(el, "from"));
        var to = Eval(Attr(el, "to"));
        var text = body.Text;
        var count = from.Length == 0 ? 0 : (text.Length - text.Replace(from, "").Length) / from.Length;
        body.Replace(text.Replace(from, to));
        e.Message = $"{count} replacement(s)";
    }

    private void TracePolicy(XElement el, TraceEntry e)
    {
        var source = Attr(el, "source");
        var message = el.Element("message")?.Value ?? Text(el);
        e.Message = $"[{source}] {Eval(message)}";
        foreach (var m in el.Elements("metadata")) e.Details[m.Attribute("name")?.Value ?? "?"] = m.Attribute("value")?.Value ?? "";
    }

    private string? ContentType() => Headers().GetValueOrDefault("Content-Type", null!);

    // ───────────────────────── expression helpers ─────────────────────────

    private object? Evaluate(string raw)
    {
        if (!ExpressionEngine.TryExtract(raw, out var body, out var isBlock)) return raw;
        if (ExpressionEngine.IsUnterminated(raw))
        {
            throw new PolicyRuntimeException(_section, "ExpressionSyntax", $"Unterminated expression: {Truncate(raw, 120)}");
        }
        var compiled = _env.Expressions.Compile(body, isBlock);
        if (!compiled.Success)
        {
            var err = compiled.Diagnostics.First(d => d.Severity == "error");
            throw new PolicyRuntimeException(_section, "ExpressionCompile", $"Expression error (line {err.Line}): {err.Message} — in {Truncate(raw, 160)}");
        }
        try
        {
            return compiled.Evaluate!(_ctx);
        }
        catch (Exception ex)
        {
            var inner = ex is System.Reflection.TargetInvocationException tie ? tie.InnerException ?? ex : ex;
            throw new PolicyRuntimeException(_section, "ExpressionValueEvaluationFailure",
                $"Expression evaluation failed: {inner.GetType().Name}: {inner.Message} — in {Truncate(raw, 160)}");
        }
    }

    private string Eval(string raw) => Evaluate(raw) switch
    {
        null => string.Empty,
        string s => s,
        bool b => b ? "True" : "False",
        JToken j => j.ToString(Newtonsoft.Json.Formatting.None),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        var o => o.ToString() ?? string.Empty
    };

    private static bool ToBool(object? value) => value switch
    {
        bool b => b,
        string s => bool.TryParse(s, out var r) && r,
        null => false,
        _ => Convert.ToBoolean(value, CultureInfo.InvariantCulture)
    };

    private static string Attr(XElement el, string name)
        => el.Attribute(name)?.Value ?? throw new PolicyRuntimeException(el.Name.LocalName, "MissingAttribute", $"<{el.Name.LocalName}> requires attribute '{name}'.");

    private static string Text(XElement el) => string.Concat(el.Nodes().OfType<XText>().Select(t => t.Value)).Trim();

    /// <summary>Raw inner content (text + any markup) as the author wrote it — set-body may contain XML.</summary>
    private static string InnerRaw(XElement el)
    {
        if (!el.HasElements) return string.Concat(el.Nodes().OfType<XText>().Select(t => t.Value));
        var reader = el.CreateReader();
        reader.MoveToContent();
        return reader.ReadInnerXml();
    }

    private static string CombineUrl(string baseUrl, string path, string query)
    {
        var b = baseUrl.TrimEnd('/');
        var p = string.IsNullOrEmpty(path) || path == "/" ? string.Empty : "/" + path.TrimStart('/');
        return b + p + query;
    }

    private static Dictionary<string, string> Flatten(HeaderBag headers) => headers.ToDictionary(
        kv => kv.Key,
        kv => IsSensitiveHeader(kv.Key) ? Mask(string.Join(",", kv.Value)) : string.Join(",", kv.Value),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsSensitiveHeader(string name) =>
        name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("key", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("token", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Cookie", StringComparison.OrdinalIgnoreCase);

    public static bool IsSensitiveVariable(string name) =>
        name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("pwd", StringComparison.OrdinalIgnoreCase) ||
        (name.Contains("token", StringComparison.OrdinalIgnoreCase) && !name.Contains("CacheKey", StringComparison.OrdinalIgnoreCase) && !name.Contains("Url", StringComparison.OrdinalIgnoreCase));

    public static string Mask(string value)
    {
        if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return "Bearer " + Mask(value[7..]);
        return value.Length <= 8 ? "••••" : value[..4] + "••••" + value[^4..];
    }

    private static readonly Regex SecretQuery = new(@"((?:password|client_secret|sig|code|key|token)=)[^&\s""]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static string RedactUrl(string url) => SecretQuery.Replace(url, "$1••••");
    private static string RedactBody(string body) => SecretQuery.Replace(body, "$1••••");

    private static string Truncate(string? s, int max) => s == null ? string.Empty : s.Length <= max ? s : s[..max] + $"… (+{s.Length - max} chars)";
    private static string FirstLine(string s) => s.Split('\n')[0].Trim();

    // ───────────────────────── trace plumbing ─────────────────────────

    private TraceEntry Begin(XElement el, string policy, string message)
    {
        var origin = el.Annotation<PolicyOrigin>();
        var entry = new TraceEntry
        {
            Depth = _depth,
            Section = _section,
            Policy = policy,
            Scope = origin?.Scope ?? "?",
            Fragment = origin?.Fragment,
            Line = origin?.Line ?? 0,
            Message = message,
            StartMs = _clock.Elapsed.TotalMilliseconds
        };
        _trace.Entries.Add(entry);
        return entry;
    }

    private void End(TraceEntry entry, double startMs) => entry.DurationMs = Math.Round(_clock.Elapsed.TotalMilliseconds - startMs, 2);

    private void Info(string section, string message, string status) => _trace.Entries.Add(new TraceEntry
    {
        Depth = 0, Section = section, Policy = "·", Scope = "gateway", Status = status, Message = message, StartMs = _clock.Elapsed.TotalMilliseconds
    });
}

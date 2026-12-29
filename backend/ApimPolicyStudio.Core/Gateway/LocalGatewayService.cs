using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using ApimPolicyStudio.Core.Gateway.Runtime;
using ApimPolicyStudio.Core.Models;
using Newtonsoft.Json.Linq;

namespace ApimPolicyStudio.Core.Gateway;

public sealed class GatewayRequestInput
{
    public string Method { get; set; } = "GET";
    /// <summary>Path after the gateway prefix, e.g. /space/1.0/planets/123.</summary>
    public string Path { get; set; } = "/";
    public Dictionary<string, string[]> Query { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string[]> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; set; } = Array.Empty<byte>();
    public string ClientIp { get; set; } = "127.0.0.1";
    public string Scheme { get; set; } = "https";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 443;
    /// <summary>False for load test traffic: it runs as usual but isn't added to the recent traces.</summary>
    public bool KeepTrace { get; set; } = true;
}

public sealed class GatewayResult
{
    public int StatusCode { get; set; }
    public string StatusReason { get; set; } = string.Empty;
    public Dictionary<string, string[]> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; set; } = Array.Empty<byte>();
    public required GatewayTrace Trace { get; set; }
}

/// <summary>
/// The local APIM gateway: routes a request to an API operation, builds the effective policy,
/// runs it with real downstream calls, and keeps the last traces for the trace viewer.
/// </summary>
public sealed class LocalGatewayService
{
    private readonly GatewayWorkspaceStore _store;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ExpressionEngine _expressions;
    private readonly GatewayState _state = new();
    private readonly PolicyResolver _resolver = new();
    private readonly ConcurrentQueue<GatewayTrace> _recent = new();
    private const int MaxTraces = 100;

    public LocalGatewayService(GatewayWorkspaceStore store, IHttpClientFactory httpFactory, ExpressionEngine expressions)
    {
        _store = store;
        _httpFactory = httpFactory;
        _expressions = expressions;
    }

    public GatewayState State => _state;
    public IEnumerable<GatewayTrace> RecentTraces => _recent.Reverse();
    public GatewayTrace? GetTrace(string id) => _recent.FirstOrDefault(t => t.Id == id);

    public IReadOnlyDictionary<string, string?> NamedValueLookup()
    {
        var ws = _store.Current;
        return PolicyResolver.BuildNamedValueLookup(ws.Project.NamedValues, ws.NamedValueOverrides);
    }

    /// <summary>
    /// Lookup for anything shown to a person: secret named values stay as their {{reference}}
    /// so a resolved policy never carries the secret into the browser or a trace.
    /// </summary>
    public IReadOnlyDictionary<string, string?> DisplayNamedValueLookup()
    {
        var real = NamedValueLookup();
        var display = new Dictionary<string, string?>(real, StringComparer.OrdinalIgnoreCase);
        var secretKeys = _store.Current.Project.NamedValues.Where(n => n.Secret)
            .SelectMany(n => new[] { n.DisplayName, n.Name })
            .Where(k => !string.IsNullOrEmpty(k))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // null = "leave the {{reference}} exactly as the policy wrote it"
        foreach (var key in secretKeys) display[key] = null;
        return display;
    }

    /// <summary>Every secret value currently known locally (secret named values incl. overrides).</summary>
    public IReadOnlyCollection<string> SecretValues()
    {
        var real = NamedValueLookup();
        var secrets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var nv in _store.Current.Project.NamedValues.Where(n => n.Secret))
        {
            foreach (var key in new[] { nv.DisplayName, nv.Name })
            {
                if (!string.IsNullOrEmpty(key) && real.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) && v.Length >= 4) secrets.Add(v);
            }
        }
        return secrets;
    }

    public Dictionary<string, string> BackendUrls()
    {
        var ws = _store.Current;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var nv = NamedValueLookup();
        foreach (var b in ws.Project.Backends)
        {
            var url = PolicyResolver.SubstituteNamedValues(b.Url ?? string.Empty, nv);
            if (!string.IsNullOrWhiteSpace(url)) map[b.Name] = url;
        }
        foreach (var (k, v) in ws.BackendOverrides) map[k] = v;
        return map;
    }

    public EffectivePolicy ResolveFor(string apiName, string? operationName, string? productName)
    {
        var ws = _store.Current;
        var api = ws.Project.Apis.FirstOrDefault(a => string.Equals(a.Name, apiName, StringComparison.OrdinalIgnoreCase))
                  ?? throw new KeyNotFoundException($"API '{apiName}' is not in the loaded project.");
        var op = operationName == null ? null : api.Operations.FirstOrDefault(o => string.Equals(o.Name, operationName, StringComparison.OrdinalIgnoreCase));
        var product = productName == null ? null : ws.Project.Products.FirstOrDefault(p => string.Equals(p.Name, productName, StringComparison.OrdinalIgnoreCase));
        return _resolver.Resolve(ws.Project, api, op, product, DisplayNamedValueLookup());
    }

    public async Task<GatewayResult> HandleAsync(GatewayRequestInput input, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var ws = _store.Current;
        var trace = new GatewayTrace
        {
            IncomingRequest = new HttpSnapshot
            {
                Method = input.Method,
                Url = input.Path + QueryString(input.Query),
                Headers = input.Headers.ToDictionary(k => k.Key, v => PolicyExecutor.IsSensitiveHeader(v.Key) ? PolicyExecutor.Mask(string.Join(",", v.Value)) : string.Join(",", v.Value)),
                Body = Truncate(Encoding.UTF8.GetString(input.Body), 20000)
            }
        };

        try
        {
            var match = OperationRouter.Match(ws.Project, input.Method, input.Path, input.Headers, input.Query, out var failure);
            if (match == null && input.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase) &&
                input.Headers.TryGetValue("Access-Control-Request-Method", out var preflightMethod) && preflightMethod.Length > 0)
            {
                // Like APIM: a CORS preflight with no OPTIONS operation is matched to the operation it is asking about
                match = OperationRouter.Match(ws.Project, preflightMethod[0], input.Path, input.Headers, input.Query, out failure);
            }
            if (match == null)
            {
                return Finish(trace, sw, input.KeepTrace, Error(404, "Resource Not Found", failure ?? "No matching operation."));
            }

            trace.Api = match.Api.Name;
            trace.Operation = match.Operation.Name;

            // Subscription: APIM resolves the key to a subscription scoped to a product
            var isPreflight = input.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase) && input.Headers.ContainsKey("Access-Control-Request-Method");
            var (subscription, product, subError) = isPreflight ? (null, null, null) : ResolveSubscription(ws, match.Api, input);
            if (subError != null)
            {
                return Finish(trace, sw, input.KeepTrace, Error(401, "Access Denied", subError));
            }
            trace.Product = product?.Name;
            trace.Subscription = subscription?.Name;

            var nv = NamedValueLookup();
            var effective = _resolver.Resolve(ws.Project, match.Api, match.Operation, product, nv);
            trace.EffectivePolicyXml = _resolver.Resolve(ws.Project, match.Api, match.Operation, product, DisplayNamedValueLookup()).ToAnnotatedXml();
            trace.Warnings.AddRange(effective.Errors);
            if (effective.MissingNamedValues.Count > 0)
            {
                trace.Warnings.Add("Named values with no local value: " + string.Join(", ", effective.MissingNamedValues) +
                                   ". Secret values aren't in the repo — set them under Gateway → Named values.");
            }

            var ctx = BuildContext(input, match, subscription, product, trace);
            var serviceUrl = ws.ServiceUrlOverrides.TryGetValue(match.Api.Name, out var su) ? su : PolicyResolver.SubstituteNamedValues(match.Api.ServiceUrl ?? string.Empty, nv);
            if (!string.IsNullOrWhiteSpace(serviceUrl) && Uri.TryCreate(serviceUrl, UriKind.Absolute, out var serviceUri))
            {
                var a = (SimpleApi)ctx.Api;
                ctx.Api = a with { ServiceUrl = serviceUri };
            }

            var env = new ExecutionEnvironment
            {
                BackendUrls = BackendUrls(),
                Http = _httpFactory.CreateClient("gateway"),
                State = _state,
                Expressions = _expressions,
                AllowManagedIdentity = ws.AllowManagedIdentity,
                ServiceUrlFallback = serviceUrl,
                MockExample = FindExample(match.Api, match.Operation)
            };

            var executor = new PolicyExecutor(env, ctx, trace);
            await executor.RunAsync(effective.Root, ct);
            executor.ApplyPendingCors();

            trace.FinalVariables = ctx.MutableVariables.ToDictionary(k => k.Key, v =>
                PolicyExecutor.IsSensitiveVariable(v.Key) ? "••••" : Truncate(VariableTypes.Describe(v.Value), 500));

            var response = ctx.MutableResponse;
            var result = new GatewayResult
            {
                StatusCode = response.StatusCode,
                StatusReason = response.StatusReason,
                Headers = response.MutableHeaders.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase),
                Body = response.MutableBody.Bytes,
                Trace = trace
            };
            return Finish(trace, sw, input.KeepTrace, result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            trace.Error = ex.Message;
            return Finish(trace, sw, input.KeepTrace, Error(500, "Gateway Error", ex.Message));
        }

        GatewayResult Error(int code, string reason, string message) => new()
        {
            StatusCode = code,
            StatusReason = reason,
            Headers = new(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = new[] { "application/json" } },
            Body = Encoding.UTF8.GetBytes(new JObject { ["statusCode"] = code, ["message"] = message }.ToString(Newtonsoft.Json.Formatting.None)),
            Trace = trace
        };
    }

    private GatewayResult Finish(GatewayTrace trace, Stopwatch sw, bool keep, GatewayResult result)
    {
        trace.TotalMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        trace.FinalResponse = new HttpSnapshot
        {
            StatusCode = result.StatusCode,
            StatusReason = result.StatusReason,
            Headers = result.Headers.ToDictionary(k => k.Key, v => string.Join(",", v.Value)),
            Body = Truncate(Encoding.UTF8.GetString(result.Body), 20000),
            DurationMs = trace.TotalMs
        };
        result.Headers["x-studio-trace-id"] = new[] { trace.Id };
        TraceRedactor.Redact(trace, SecretValues());
        result.Trace = trace;

        if (!keep) return result;
        _recent.Enqueue(trace);
        while (_recent.Count > MaxTraces && _recent.TryDequeue(out _)) { }
        return result;
    }

    private static (ISubscription? Subscription, Product? Product, string? Error) ResolveSubscription(GatewayWorkspace ws, ApiDefinition api, GatewayRequestInput input)
    {
        var headerName = api.SubscriptionKeyParameterName ?? "Ocp-Apim-Subscription-Key";
        var queryName = api.SubscriptionKeyQueryParameterName ?? "subscription-key";
        string? key = null;
        if (input.Headers.TryGetValue(headerName, out var h) && h.Length > 0) key = h[0];
        else if (input.Query.TryGetValue(queryName, out var q) && q.Length > 0) key = q[0];

        var productsWithApi = ws.Project.Products.Where(p => p.Apis.Contains(api.Name, StringComparer.OrdinalIgnoreCase)).ToList();

        if (key == null)
        {
            if (api.SubscriptionRequired && ws.EnforceSubscriptionKeys)
            {
                return (null, null, $"Access denied due to missing subscription key. Make sure to include subscription key when making requests to an API (header '{headerName}'). Add a local test key under Gateway → Subscriptions, or turn off key enforcement.");
            }
            return (null, null, null);
        }

        var local = ws.Subscriptions.FirstOrDefault(s => s.Key == key);
        if (local == null)
        {
            if (!ws.EnforceSubscriptionKeys) return (null, productsWithApi.FirstOrDefault(), null);
            return (null, null, "Access denied due to invalid subscription key. Make sure to provide a valid key for an active subscription. Local keys are configured under Gateway → Subscriptions.");
        }

        var product = local.Product == null ? productsWithApi.FirstOrDefault()
            : ws.Project.Products.FirstOrDefault(p => string.Equals(p.Name, local.Product, StringComparison.OrdinalIgnoreCase));
        if (product != null && !product.Apis.Contains(api.Name, StringComparer.OrdinalIgnoreCase) && ws.EnforceSubscriptionKeys)
        {
            return (null, null, $"Subscription '{local.Name}' is scoped to product '{product.Name}', which does not include API '{api.Name}'.");
        }

        var sub = new SimpleSubscription(DateTime.UtcNow.AddDays(-1), null, "local-" + local.Name, key, local.Name, key, key, DateTime.UtcNow.AddDays(-1));
        return (sub, product, null);
    }

    private static GatewayContext BuildContext(GatewayRequestInput input, RouteMatch match, ISubscription? subscription, Product? product, GatewayTrace trace)
    {
        var ctx = new GatewayContext(message => trace.Entries.Add(new TraceEntry { Policy = "context.Trace", Section = "trace", Scope = "expression", Status = "info", Message = message }));

        var original = new MutableUrl { Scheme = input.Scheme, Host = input.Host, Port = input.Port, Path = input.Path, QueryValues = new HeaderBag(input.Query) };
        var req = ctx.MutableRequest;
        req.Method = input.Method.ToUpperInvariant();
        req.IpAddress = input.ClientIp;
        req.OriginalMutableUrl = original;
        // Like APIM: context.Request.Url is the backend-relative URL (operation path)
        req.MutableUrl = new MutableUrl { Scheme = input.Scheme, Host = input.Host, Port = input.Port, Path = match.RemainingPath, QueryValues = new HeaderBag(input.Query) };
        req.MutableHeaders = new HeaderBag(input.Headers);
        req.MutableBody = new MessageBody(input.Body, input.Headers.TryGetValue("Content-Type", out var ctype) ? ctype.FirstOrDefault() : null);
        foreach (var (k, v) in match.Parameters) req.MutableMatchedParameters[k] = v;

        var api = match.Api;
        Uri.TryCreate(api.ServiceUrl ?? string.Empty, UriKind.Absolute, out var serviceUri);
        ctx.Api = new SimpleApi(api.Name, api.DisplayName, api.Path, api.Protocols, serviceUri!,
            new SimpleKeyNames(api.SubscriptionKeyParameterName ?? "Ocp-Apim-Subscription-Key", api.SubscriptionKeyQueryParameterName ?? "subscription-key"),
            api.ApiVersion ?? string.Empty, api.ApiRevision, api.IsCurrent);
        ctx.Operation = new SimpleOperation(match.Operation.Name, match.Operation.Method.ToUpperInvariant(), match.Operation.DisplayName, match.Operation.UrlTemplate);
        ctx.Subscription = subscription!;
        if (product != null)
        {
            ctx.Product = new SimpleProduct(Array.Empty<IApi>(), product.ApprovalRequired, product.Groups.Select(g => new SimpleGroup(g, g)).ToArray(),
                product.Name, product.DisplayName, product.Published ? "published" : "notPublished", product.SubscriptionsLimit, product.SubscriptionRequired);
        }
        return ctx;
    }

    private static string? FindExample(ApiDefinition api, Operation op)
    {
        if (string.IsNullOrEmpty(api.SpecificationContent)) return null;
        try
        {
            var spec = JObject.Parse(api.SpecificationContent);
            foreach (var path in (spec["paths"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
            {
                foreach (var m in (path.Value as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                {
                    if (!string.Equals((string?)m.Value["operationId"], op.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    var ok = m.Value["responses"]?["200"] ?? m.Value["responses"]?["201"];
                    var content = ok?["content"]?.First?.First;
                    var example = content?["example"] ?? content?["examples"]?.First?.First?["value"];
                    return example?.ToString(Newtonsoft.Json.Formatting.Indented);
                }
            }
        }
        catch
        {
            // Spec is optional for mock-response
        }
        return null;
    }

    private static string QueryString(Dictionary<string, string[]> q) => q.Count == 0 ? string.Empty
        : "?" + string.Join("&", q.SelectMany(kv => kv.Value.Select(v => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(v)}")));

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + $"… (+{s.Length - max} chars)";
}

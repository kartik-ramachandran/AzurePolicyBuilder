namespace ApimPolicyStudio.Core.Gateway;

public enum SupportLevel
{
    /// <summary>Executes with the same semantics as the APIM gateway.</summary>
    Native,
    /// <summary>Executes for real, but state (counters, cache) is local to this machine.</summary>
    LocalState,
    /// <summary>Runs an approximation (e.g. managed identity uses your az login).</summary>
    Emulated,
    /// <summary>Recorded in the trace but has no side effect (loggers, metrics).</summary>
    TraceOnly,
    /// <summary>Structural element handled by its parent, not executed on its own.</summary>
    Structural,
    Unsupported
}

public sealed record PolicyInfo(string Name, SupportLevel Level, string Note, string[] RequiredAttributes, Dictionary<string, string[]>? EnumAttributes = null);

/// <summary>Single source of truth for which policies the local gateway runs and how faithfully.</summary>
public static class PolicyCatalog
{
    private static readonly string[] Bool = { "true", "false" };

    public static readonly IReadOnlyDictionary<string, PolicyInfo> Policies = new[]
    {
        P("base", SupportLevel.Structural, "Replaced by the enclosing scope's section."),
        P("include-fragment", SupportLevel.Native, "Inlined from the project's policy fragments.", "fragment-id"),
        P("choose", SupportLevel.Native, "Conditions are compiled C# expressions."),
        P("when", SupportLevel.Structural, "", "condition"),
        P("otherwise", SupportLevel.Structural, ""),
        P("set-variable", SupportLevel.Native, "APIM's variable type restrictions are enforced.", "name", "value"),
        P("set-header", SupportLevel.Native, "", new[] { "name" }, new() { ["exists-action"] = new[] { "override", "skip", "append", "delete" } }),
        P("set-query-parameter", SupportLevel.Native, "", new[] { "name" }, new() { ["exists-action"] = new[] { "override", "skip", "append", "delete" } }),
        P("set-method", SupportLevel.Native, ""),
        P("set-url", SupportLevel.Structural, "Used inside send-request."),
        P("rewrite-uri", SupportLevel.Native, "{param} placeholders resolve from the matched URL template.", new[] { "template" }, new() { ["copy-unmatched-params"] = Bool }),
        P("set-backend-service", SupportLevel.Native, "backend-id resolves through backends + your local backend overrides."),
        P("forward-request", SupportLevel.Native, "Real HTTP call to the downstream API.", Array.Empty<string>(), new() { ["follow-redirects"] = Bool, ["buffer-request-body"] = Bool, ["fail-on-error-status-code"] = Bool }),
        P("set-body", SupportLevel.Native, "Liquid templates use DotLiquid like APIM.", Array.Empty<string>(), new() { ["template"] = new[] { "liquid", "none" } }),
        P("set-status", SupportLevel.Native, "", "code"),
        P("return-response", SupportLevel.Native, "Stops the pipeline; outbound does not run."),
        P("mock-response", SupportLevel.Native, "Uses the OpenAPI example for the status code when present."),
        P("send-request", SupportLevel.Native, "Real HTTP call.", new[] { "response-variable-name" }, new() { ["mode"] = new[] { "new", "copy" }, ["ignore-error"] = Bool }),
        P("send-one-way-request", SupportLevel.Native, "Real HTTP call, response discarded.", Array.Empty<string>(), new() { ["mode"] = new[] { "new", "copy" } }),
        P("retry", SupportLevel.Native, "", "condition", "count", "interval"),
        P("wait", SupportLevel.Native, "Children run sequentially.", Array.Empty<string>(), new() { ["for"] = new[] { "all", "any" } }),
        P("limit-concurrency", SupportLevel.LocalState, "Concurrency is counted on this machine only.", "key", "max-count"),
        P("validate-jwt", SupportLevel.Native, "Signature, issuer, audience and lifetime are validated against the real OpenID config.", Array.Empty<string>(),
            new() { ["require-expiration-time"] = Bool, ["require-signed-tokens"] = Bool, ["require-scheme"] = new[] { "Bearer" } }),
        P("check-header", SupportLevel.Native, "", new[] { "name", "failed-check-httpcode", "failed-check-error-message" }, new() { ["ignore-case"] = Bool }),
        P("ip-filter", SupportLevel.Native, "Caller IP is 127.0.0.1 unless you set a test IP.", new[] { "action" }, new() { ["action"] = new[] { "allow", "forbid" } }),
        P("cors", SupportLevel.Native, "Preflight and response headers.", Array.Empty<string>(), new() { ["allow-credentials"] = Bool, ["terminate-unmatched-request"] = Bool }),
        P("rate-limit", SupportLevel.LocalState, "Counters live in memory on this machine.", "calls", "renewal-period"),
        P("rate-limit-by-key", SupportLevel.LocalState, "Counters live in memory on this machine.", "calls", "renewal-period", "counter-key"),
        P("quota", SupportLevel.LocalState, "Counters live in memory on this machine.", "renewal-period"),
        P("quota-by-key", SupportLevel.LocalState, "Counters live in memory on this machine.", "renewal-period", "counter-key"),
        P("cache-lookup-value", SupportLevel.LocalState, "In-memory cache.", "key", "variable-name"),
        P("cache-store-value", SupportLevel.LocalState, "In-memory cache.", "key", "value", "duration"),
        P("cache-remove-value", SupportLevel.LocalState, "In-memory cache.", "key"),
        P("cache-lookup", SupportLevel.LocalState, "In-memory response cache.", "vary-by-developer", "vary-by-developer-groups"),
        P("cache-store", SupportLevel.LocalState, "In-memory response cache.", "duration"),
        P("authentication-managed-identity", SupportLevel.Emulated, "Token is issued to your signed-in identity (az login / VS), not the gateway's managed identity.", "resource"),
        P("authentication-basic", SupportLevel.Native, "", "username", "password"),
        P("authentication-certificate", SupportLevel.Unsupported, "Client certificates are not available locally."),
        P("json-to-xml", SupportLevel.Native, "", new[] { "apply" }, new() { ["apply"] = new[] { "always", "content-type-json" } }),
        P("xml-to-json", SupportLevel.Native, "", new[] { "kind", "apply" }, new() { ["kind"] = new[] { "javascript-friendly", "direct" }, ["apply"] = new[] { "always", "content-type-xml" } }),
        P("find-and-replace", SupportLevel.Native, "", "from", "to"),
        P("trace", SupportLevel.TraceOnly, "Written to the local trace.", "source"),
        P("log-to-eventhub", SupportLevel.TraceOnly, "Payload is shown in the trace; nothing is sent to Event Hubs.", "logger-id"),
        P("emit-metric", SupportLevel.TraceOnly, "Metric is shown in the trace; nothing is sent to App Insights.", "name"),
        P("azure-openai-emit-token-metric", SupportLevel.TraceOnly, "Shown in the trace only."),
        P("azure-openai-token-limit", SupportLevel.Unsupported, "Token counting needs the model response format."),
        P("validate-content", SupportLevel.Unsupported, "Schema validation is not emulated yet."),
        P("validate-parameters", SupportLevel.Unsupported, "Not emulated yet."),
        P("validate-status-code", SupportLevel.Unsupported, "Not emulated yet."),
        P("validate-headers", SupportLevel.Unsupported, "Not emulated yet."),
        P("xsl-transform", SupportLevel.Unsupported, "Not emulated yet."),
        P("jsonp", SupportLevel.Unsupported, "Not emulated yet."),
        P("set-backend-service-fabric", SupportLevel.Unsupported, ""),
        P("invoke-dapr-binding", SupportLevel.Unsupported, "Dapr is self-hosted gateway only."),
        P("publish-to-dapr", SupportLevel.Unsupported, "Dapr is self-hosted gateway only."),
        P("set-backend-service-dapr", SupportLevel.Unsupported, "Dapr is self-hosted gateway only."),
        P("get-authorization-context", SupportLevel.Unsupported, "Credential manager is not available locally."),
        P("proxy", SupportLevel.Unsupported, "")
    }.ToDictionary(p => p.Name, StringComparer.Ordinal);

    // Children of other policies — valid inside their parent, never executed directly.
    public static readonly HashSet<string> ChildElements = new(StringComparer.Ordinal)
    {
        "value", "openid-config", "issuer-signing-keys", "decryption-keys", "key", "audiences", "audience", "issuers", "issuer",
        "required-claims", "claim", "allowed-origins", "origin", "allowed-methods", "method", "allowed-headers", "header",
        "expose-headers", "address", "address-range", "vary-by-header", "vary-by-query-parameter", "dimension", "message",
        "set-url", "set-method", "api", "operation", "metadata", "fragment", "studio-fragment"
    };

    public static PolicyInfo? Get(string name) => Policies.TryGetValue(name, out var p) ? p : null;

    private static PolicyInfo P(string name, SupportLevel level, string note, params string[] required) => new(name, level, note, required);

    private static PolicyInfo P(string name, SupportLevel level, string note, string[] required, Dictionary<string, string[]> enums) => new(name, level, note, required, enums);
}

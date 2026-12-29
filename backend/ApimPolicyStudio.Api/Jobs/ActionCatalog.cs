using System.Text.Json;
using System.Text.RegularExpressions;
using ApimPolicyStudio.Api.Services;

namespace ApimPolicyStudio.Api.Jobs;

/// <summary>How an endpoint appears in the activity log.</summary>
/// <param name="Page">Where the person can see its outcome.</param>
/// <param name="Background">It can run as a job that outlives the page.</param>
/// <param name="CanCancel">Stopping it half way leaves nothing half written.</param>
/// <param name="LogsItself">It starts its own job entry, so only a refusal is logged here.</param>
public sealed record ActionInfo(string Kind, Func<ActionRequest, string> Title, string? Page = null, bool Background = false, bool CanCancel = false, bool LogsItself = false);

/// <summary>
/// The parts of a request a title may use. Titles name what was changed, never the value: bodies can
/// hold tokens, keys and secret named values.
/// </summary>
public sealed class ActionRequest(IServiceProvider services, RouteValueDictionary route, IQueryCollection query, JsonElement? body, string? fileName)
{
    public string? FileName => fileName;
    public string Route(string name) => route[name]?.ToString() ?? "";
    public string Query(string name) => query[name].ToString();
    public string Repo => services.GetRequiredService<GitService>().Get(Route("id"))?.Name ?? "a removed repository";

    public JsonElement? Get(params string[] path)
    {
        var e = body;
        foreach (var name in path)
        {
            if (e is not { ValueKind: JsonValueKind.Object } o) return null;
            e = o.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => (JsonElement?)p.Value).FirstOrDefault();
        }
        return e;
    }

    public string Text(params string[] path) => Get(path) switch
    {
        { ValueKind: JsonValueKind.String } s => s.GetString()!.Trim(),
        { ValueKind: JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False } v => v.ToString(),
        _ => ""
    };
    public bool Yes(string name) => Get(name) is { ValueKind: JsonValueKind.True };
    public int Count(string name) => Get(name) switch { { ValueKind: JsonValueKind.Array } a => a.GetArrayLength(), { ValueKind: JsonValueKind.Object } o => o.EnumerateObject().Count(), _ => 0 };
    public IEnumerable<string> Keys(string name) => Get(name) is { ValueKind: JsonValueKind.Object } o ? o.EnumerateObject().Select(p => p.Name).ToList() : [];
}

public static class ActionCatalog
{
    private const string Git = "/settings?tab=git", Docker = "/settings?tab=docker", Ai = "/settings?tab=ai", Gateway = "/gateway", Library = "/library", Repo = "/repo";

    private static readonly Dictionary<string, ActionInfo> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["POST api/project/import/zip"] = new("import", r => $"Import {r.FileName ?? "a ZIP file"}", "/", Background: true),
        ["POST api/project/import/folder"] = new("import", r => $"Import folder {r.Text("path")}", "/", Background: true),
        ["POST api/project/import/github"] = new("import", r => $"Import {Address(r.Text("repoUrl"))} from GitHub", "/", Background: true, CanCancel: true),
        ["POST api/azure/apim/inventory"] = new("azure-list", r => $"List what is in {r.Text("serviceName")} (Azure)", "/", Background: true, CanCancel: true),
        ["POST api/azure/apim/import"] = new("import", r => $"Import {(r.Count("apiNames") is > 0 and var n ? Plural(n, "API") : "all APIs")} from {r.Text("serviceName")} (Azure)", "/", Background: true, CanCancel: true),
        ["POST api/project/download"] = new("package", r => $"Download package for {r.Text("name")}", "/"),

        ["POST api/gateway/workspace/load-folder"] = new("load-gateway", r => $"Load {r.Text("path")} into the local gateway", Gateway, Background: true),
        ["POST api/gateway/workspace/load-project"] = new("load-gateway-project", r => $"Load {r.Text("name")} from Project Builder into the local gateway", Gateway),
        ["POST api/gateway/workspace/environment"] = new("environment", r => $"Apply environment {FileOf(r.Text("configurationYamlPath"))}", Gateway),
        ["PUT api/gateway/workspace/overrides"] = new("override", Overrides, Gateway),
        ["PUT api/gateway/workspace/settings"] = new("gateway-settings", r => string.Join(", ", new[] { ("enforceSubscriptionKeys", "subscription key check"), ("allowManagedIdentity", "managed identity") }
            .Where(s => r.Text(s.Item1) != "").Select(s => $"Turn {(r.Yes(s.Item1) ? "on" : "off")} {s.Item2}")), Gateway),
        ["POST api/gateway/workspace/subscriptions"] = new("subscription", r => $"Add local subscription {r.Text("name")}", Gateway),
        ["DELETE api/gateway/workspace/subscriptions/{name}"] = new("subscription", r => $"Delete local subscription {r.Route("name")}", Gateway),
        ["POST api/gateway/state/reset"] = new("gateway-reset", _ => "Reset local gateway counters and cache", Gateway),
        ["POST api/gateway/drift"] = new("drift", r => $"Compare with live {r.Text("serviceName")}", Repo + "?tab=drift", Background: true, CanCancel: true),
        ["POST api/gateway/export/diff"] = new("export-preview", r => $"Preview changes to {r.Text("targetFolder")}", Repo + "?tab=write", Background: true),
        ["POST api/gateway/export/write"] = new("export-write", r => $"Write {Plural(r.Count("paths"), "file")} into {r.Text("targetFolder")}{(r.Yes("applyDeletes") ? ", with deletes" : "")}", Repo + "?tab=write", Background: true),

        ["POST api/fragments"] = new("fragment", r => $"Create fragment {r.Text("name")}", Library),
        ["PUT api/fragments/{id}"] = new("fragment", r => $"Change fragment {(r.Text("name") is { Length: > 0 } n ? n : r.Route("id"))}", Library),
        ["DELETE api/fragments/{id}"] = new("fragment", r => $"Delete fragment {r.Route("id")}", Library),
        ["POST api/library/products"] = new("product", r => $"Save product {r.Text("name")}", Library),
        ["DELETE api/library/products/{name}"] = new("product", r => $"Delete product {r.Route("name")}", Library),
        ["POST api/library/named-values"] = new("named-value", r => $"Save named value {r.Text("name")}{(r.Yes("secret") ? " (secret)" : "")}", Library),
        ["DELETE api/library/named-values/{name}"] = new("named-value", r => $"Delete named value {r.Route("name")}", Library),

        ["POST api/settings/git"] = new("git-settings", r => $"Connect repository {r.Text("name")}{(r.Text("token") != "" ? ", with a token" : "")}", Git),
        ["PUT api/settings/git/{id}"] = new("git-settings", r => $"Change repository {r.Repo}{(r.Get("token") is { ValueKind: JsonValueKind.String } t ? t.GetString() == "" ? ", token removed" : ", token replaced" : "")}", Git),
        ["DELETE api/settings/git/{id}"] = new("git-settings", r => $"Forget repository {r.Repo}", Git),
        ["POST api/settings/git/{id}/test"] = new("git-test", r => $"Test connection to {r.Repo}", Git, Background: true, CanCancel: true),
        ["POST api/settings/git/{id}/sync"] = new("git-sync", r => $"Clone or pull {r.Repo}", Git, Background: true),
        ["POST api/settings/git/{id}/checkout"] = new("git-checkout", r => $"{(r.Yes("create") ? "Create" : "Switch to")} branch {r.Text("branch")} in {r.Repo}", Git, Background: true),
        ["POST api/settings/git/{id}/commit"] = new("git-commit", r => $"Commit {Plural(r.Count("paths"), "file")} in {r.Repo}", Git, Background: true),

        ["POST api/settings/docker/build"] = new("docker-build", _ => "Build the Docker image", Docker, LogsItself: true),
        ["POST api/settings/docker/run"] = new("docker-run", _ => "Run the Docker container", Docker, LogsItself: true),
        ["POST api/settings/docker/start"] = new("docker", _ => "Start the Docker container", Docker, Background: true),
        ["POST api/settings/docker/stop"] = new("docker", r => r.Query("remove").Equals("true", StringComparison.OrdinalIgnoreCase) ? "Remove the Docker container" : "Stop the Docker container", Docker, Background: true),
        ["POST api/settings/docker/reset-data"] = new("docker", _ => "Remove the Docker container and its data", Docker, Background: true),

        ["PUT api/ai/{provider}"] = new("ai-settings", r => $"Save {Provider(r)} settings{(r.Text("key") != "" ? ", with a new key" : "")}", Ai),
        ["DELETE api/ai/{provider}"] = new("ai-settings", r => $"Remove {Provider(r)}", Ai),
        ["POST api/ai/{provider}/test"] = new("ai-test", r => $"Test {Provider(r)}", Ai, Background: true, CanCancel: true),
        ["POST api/ai/chat"] = new("ai-chat", r => $"Ask Porter: {(r.Text("task") is { Length: > 0 } t ? t : "a question")}", null, Background: true, CanCancel: true),

        ["POST api/tester/send"] = new("send", r => $"Send {r.Text("request", "method")} {Address(r.Text("request", "url"))}", "/api-tester", Background: true, CanCancel: true),
        ["POST api/tester/run"] = new("run", r => $"Run collection {r.Text("name")} ({Plural(r.Count("requests"), "request")})", "/api-tester", Background: true, CanCancel: true),
        ["POST api/tester/load"] = new("load-test", _ => "Start a load test", "/api-tester?tab=load", LogsItself: true),
        ["DELETE api/tester/results"] = new("tester", _ => "Clear test results", "/api-tester?tab=results"),
        ["DELETE api/tester/load"] = new("tester", _ => "Clear load tests", "/api-tester?tab=load")
    };

    /// <summary>Checks and look-ups that change nothing and run while someone types or a page opens.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "POST api/validate", "POST api/validate/expression", "POST api/gateway/validate", "POST api/gateway/expression/run", "POST api/project/generate",
        "POST api/fragments/{id}/increment-usage", "POST api/ai/{provider}/models", "POST api/tester/load/{id}/stop", "POST api/jobs/{id}/cancel", "POST api/jobs/{id}/seen"
    };

    /// <summary>null when the request shouldn't be logged. An endpoint nobody described is still logged, by its address.</summary>
    public static ActionInfo? Find(string method, string route)
    {
        var key = $"{method} {route.Trim('/')}";
        if (Ignored.Contains(key)) return null;
        return Known.GetValueOrDefault(key) ?? new ActionInfo("other", _ => key);
    }

    public static string Plural(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    /// <summary>Keys, tokens and passwords in an address are masked.</summary>
    public static string Address(string url)
    {
        url = Regex.Replace(url, "(?<=^https?://)[^/?#@]*@", "••••@", RegexOptions.IgnoreCase);
        return Regex.Replace(url, "([?&])([^=&#]+)=([^&#]*)", m => SecretParameter.IsMatch(m.Groups[2].Value) ? $"{m.Groups[1].Value}{m.Groups[2].Value}=••••" : m.Value);
    }

    private static readonly Regex SecretParameter = new("(key|token|secret|sig|signature|password|pwd|code|auth)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string FileOf(string path) => path.Length == 0 ? "settings" : Path.GetFileName(path.Replace('\\', '/'));

    private static string Provider(ActionRequest r) => r.Route("provider").ToLowerInvariant() switch { "claude" => "Claude", "openai" => "OpenAI", "azure" => "Azure OpenAI", "ollama" => "Ollama", var p => p };

    private static string Overrides(ActionRequest r)
    {
        var parts = new[] { ("namedValues", "named value"), ("backends", "backend"), ("serviceUrls", "service URL for") }
            .Where(p => r.Count(p.Item1) > 0).Select(p => $"{p.Item2} {string.Join(", ", r.Keys(p.Item1))}").ToList();
        return "Set local " + (parts.Count == 0 ? "overrides" : string.Join("; ", parts));
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using ApimPolicyStudio.Core.Services;
using Microsoft.AspNetCore.DataProtection;

namespace ApimPolicyStudio.Api.Services;

/// <summary>What the browser may see. The key itself is never returned.</summary>
public sealed record AiProviderInfo(string Id, string Model, string BaseUrl, string ApiVersion, bool HasKey, DateTime? KeySetAt, bool Configured);

public sealed record AiSettings(string? Active, List<AiProviderInfo> Providers);

/// <param name="Key">null = keep the stored key, "" = remove it, anything else = replace it.</param>
public sealed record AiProviderInput(string? Model, string? BaseUrl, string? ApiVersion, string? Key);

/// <param name="Task">What was asked for, for the activity log.</param>
public sealed record AiChatRequest(string System, string Prompt, string? Task = null);

/// <summary>A problem the user can act on; the message is shown as is.</summary>
public sealed class AiException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The assistant's AI providers. Keys are encrypted with Data Protection and used only from here,
/// so they never sit in the browser.
/// </summary>
public sealed class AiService
{
    private sealed record Effective(string Id, string Model, string BaseUrl, string ApiVersion, string? Key);

    public static readonly string[] Providers = { "claude", "openai", "azure", "ollama" };

    private readonly StudioDatabase _db;
    private readonly IDataProtector _protector;
    private readonly IHttpClientFactory _http;

    public AiService(StudioDatabase db, IDataProtectionProvider protection, IHttpClientFactory http)
    {
        _db = db;
        _protector = protection.CreateProtector("ApimPolicyStudio.AiKey.v1");
        _http = http;
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = @"CREATE TABLE IF NOT EXISTS AiProviders (
    Id TEXT PRIMARY KEY,
    Model TEXT NOT NULL,
    BaseUrl TEXT NOT NULL,
    ApiVersion TEXT NOT NULL DEFAULT '',
    KeyProtected TEXT,
    KeySetAt TEXT,
    Active INTEGER NOT NULL DEFAULT 0
);";
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ settings

    private static Effective Defaults(string id) => id switch
    {
        "claude" => new(id, "claude-opus-5-6", "https://api.anthropic.com", "", null),
        "openai" => new(id, "gpt-4", "https://api.openai.com/v1", "", null),
        "azure" => new(id, "", "", "2024-10-21", null),
        // Inside the container "localhost" is the container itself; Ollama runs on the host
        _ => new(id, "", Environment.GetEnvironmentVariable("APIM_STUDIO_CONTAINER") == "1" ? "http://host.docker.internal:11434" : "http://localhost:11434", "", null)
    };

    public AiSettings Get()
    {
        string? active = null;
        var saved = new Dictionary<string, AiProviderInfo>();
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Id, Model, BaseUrl, ApiVersion, KeyProtected, KeySetAt, Active FROM AiProviders";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var e = new Effective(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : Unprotect(r.GetString(4)));
            saved[e.Id] = new(e.Id, e.Model, e.BaseUrl, e.ApiVersion, e.Key != null,
                e.Key == null || r.IsDBNull(5) ? null : DateTime.Parse(r.GetString(5)).ToUniversalTime(), Problem(e) == null);
            if (r.GetBoolean(6)) active = e.Id;
        }
        return new(active, Providers.Select(id =>
        {
            if (saved.TryGetValue(id, out var s)) return s;
            var d = Defaults(id);
            return new AiProviderInfo(id, d.Model, d.BaseUrl, d.ApiVersion, false, null, false);
        }).ToList());
    }

    /// <summary>Saves the provider and makes it the one the assistant uses.</summary>
    public AiSettings Save(string id, AiProviderInput input)
    {
        var e = Resolve(id, input);
        if (Problem(e) is { } problem) throw new AiException(problem);
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
INSERT INTO AiProviders (Id, Model, BaseUrl, ApiVersion) VALUES ($id,$m,$b,$v)
  ON CONFLICT(Id) DO UPDATE SET Model=$m, BaseUrl=$b, ApiVersion=$v;
UPDATE AiProviders SET Active = (Id = $id);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$m", e.Model);
        cmd.Parameters.AddWithValue("$b", e.BaseUrl);
        cmd.Parameters.AddWithValue("$v", e.ApiVersion);
        if (input.Key != null)
        {
            cmd.CommandText += "UPDATE AiProviders SET KeyProtected=$k, KeySetAt=$ks WHERE Id=$id;";
            cmd.Parameters.AddWithValue("$k", e.Key == null ? DBNull.Value : _protector.Protect(e.Key));
            cmd.Parameters.AddWithValue("$ks", e.Key == null ? DBNull.Value : DateTime.UtcNow.ToString("O"));
        }
        cmd.ExecuteNonQuery();
        tx.Commit();
        return Get();
    }

    /// <summary>Forgets the provider and deletes its key.</summary>
    public AiSettings Remove(string id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM AiProviders WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        return Get();
    }

    private Effective Resolve(string id, AiProviderInput? input)
    {
        if (!Providers.Contains(id)) throw new AiException("Unknown AI provider.");
        var e = Defaults(id);
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT Model, BaseUrl, ApiVersion, KeyProtected FROM AiProviders WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (r.Read()) e = new(id, r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : Unprotect(r.GetString(3)));
        }
        if (input == null) return e;
        var key = input.Key == null ? e.Key : input.Key.Trim();
        var url = (input.BaseUrl ?? e.BaseUrl).Trim().TrimEnd('/');
        return e with
        {
            Model = (input.Model ?? e.Model).Trim(),
            BaseUrl = url.Length == 0 ? Defaults(id).BaseUrl : url,
            ApiVersion = string.IsNullOrWhiteSpace(input.ApiVersion) ? e.ApiVersion : input.ApiVersion.Trim(),
            Key = string.IsNullOrEmpty(key) ? null : key
        };
    }

    private string? Unprotect(string v)
    {
        try { return _protector.Unprotect(v); }
        catch (CryptographicException) { return null; }
    }

    private static string? Problem(Effective e, bool needModel = true)
    {
        if (e.Id == "azure" && e.BaseUrl.Length == 0) return "Enter your Azure endpoint.";
        if (!Uri.TryCreate(e.BaseUrl, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return "The address must start with http:// or https://.";
        if (e.Key != null && u.Scheme == "http" && !u.IsLoopback && u.Host != "host.docker.internal") return "Use an https:// address, so the key isn't sent unencrypted.";
        // OpenAI-compatible servers on another address (LM Studio, vLLM...) often need no key
        var keyless = e.Id == "ollama" || (e.Id == "openai" && u.Host != "api.openai.com");
        if (e.Key == null && !keyless) return "Enter an API key.";
        if (needModel && e.Model.Length == 0) return e.Id == "azure" ? "Enter the deployment name." : "Choose a model.";
        return null;
    }

    // ------------------------------------------------------------------ calls

    public Task<string> ChatAsync(string system, string prompt, CancellationToken ct)
    {
        var active = Get().Active ?? throw new AiException("No AI provider is set up. Add one in Settings.");
        return SendAsync(Resolve(active, null), system, prompt, ct);
    }

    public async Task<string> TestAsync(string id, AiProviderInput input, CancellationToken ct)
    {
        var e = Resolve(id, input);
        await SendAsync(e, "Reply with the single word OK.", "Are you there?", ct);
        return $"Connected. {e.Model} replied.";
    }

    public Task<List<string>> ModelsAsync(string id, AiProviderInput input, CancellationToken ct)
    {
        var e = Resolve(id, input);
        if (Problem(e, needModel: false) is { } problem) throw new AiException(problem);
        return Guard(e, async () =>
        {
            if (id == "azure") return new List<string>();
            if (id == "claude")
            {
                using var client = Claude(e);
                var page = await client.Models.List(cancellationToken: ct);
                return page.Items.Select(m => m.ID).ToList();
            }
            var json = await CallAsync(e, HttpMethod.Get, e.BaseUrl + (id == "ollama" ? "/api/tags" : "/models"), null, ct);
            return (json[id == "ollama" ? "models" : "data"]?.AsArray() ?? new JsonArray())
                .Select(m => (string?)m?[id == "ollama" ? "name" : "id"]).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList();
        });
    }

    private Task<string> SendAsync(Effective e, string system, string prompt, CancellationToken ct)
    {
        if (Problem(e) is { } problem) throw new AiException(problem);
        return Guard(e, async () =>
        {
            var text = e.Id switch
            {
                "claude" => await ClaudeAsync(e, system, prompt, ct),
                "ollama" => await OllamaAsync(e, system, prompt, ct),
                _ => await OpenAiAsync(e, system, prompt, ct)
            };
            return string.IsNullOrWhiteSpace(text) ? throw new AiException($"{e.Model} sent back an empty answer. Try again, or try another model.") : text.Trim();
        });
    }

    private static AnthropicClient Claude(Effective e) => new() { ApiKey = e.Key, BaseUrl = e.BaseUrl };

    private static async Task<string> ClaudeAsync(Effective e, string system, string prompt, CancellationToken ct)
    {
        using var client = Claude(e);
        var request = new MessageCreateParams
        {
            Model = e.Model,
            MaxTokens = 16000,
            System = system,
            Messages = [new BetaUserMessageParam { Content = prompt }]
        };
        // If a safety check declines the request, let the API retry it on its recommended model
        if (new[] { "claude-fable-5", "claude-opus-5", "claude-sonnet-5-5", "claude-sonnet-5-6" }.Any(e.Model.StartsWith))
        {
            request = request with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };
        }
        var response = await client.Beta.Messages.Create(request, ct);
        if (response.StopReason == "refusal") throw new AiException("Claude declined this request. Try rewording it.");
        if (response.StopReason == "max_tokens") throw new AiException("The answer was too long and got cut off. Try a smaller request.");
        return string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
    }

    private async Task<string> OllamaAsync(Effective e, string system, string prompt, CancellationToken ct)
    {
        var json = await CallAsync(e, HttpMethod.Post, e.BaseUrl + "/api/chat", new JsonObject
        {
            ["model"] = e.Model,
            ["stream"] = false,
            ["messages"] = Messages(system, prompt),
            // Ollama's default window is small enough to silently drop the start of a long policy
            ["options"] = new JsonObject { ["temperature"] = 0.3, ["num_ctx"] = 16384 }
        }, ct);
        return (string?)json["message"]?["content"] ?? "";
    }

    private async Task<string> OpenAiAsync(Effective e, string system, string prompt, CancellationToken ct)
    {
        var url = e.Id == "azure"
            ? $"{e.BaseUrl}/openai/deployments/{Uri.EscapeDataString(e.Model)}/chat/completions?api-version={Uri.EscapeDataString(e.ApiVersion)}"
            : e.BaseUrl + "/chat/completions";
        JsonNode json;
        try
        {
            json = await CallAsync(e, HttpMethod.Post, url, new JsonObject
            {
                ["model"] = e.Model, ["messages"] = Messages(system, prompt), ["temperature"] = 0.3, ["max_tokens"] = 4000
            }, ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest && (ex.Message.Contains("max_tokens") || ex.Message.Contains("temperature")))
        {
            // Newer reasoning models reject both of those settings
            json = await CallAsync(e, HttpMethod.Post, url, new JsonObject
            {
                ["model"] = e.Model, ["messages"] = Messages(system, prompt), ["max_completion_tokens"] = 16000
            }, ct);
        }
        var choice = json["choices"]?[0];
        if ((string?)choice?["finish_reason"] == "length") throw new AiException("The answer was too long and got cut off. Try a smaller request.");
        return (string?)choice?["message"]?["content"] ?? "";
    }

    private static JsonArray Messages(string system, string prompt) => new(
        new JsonObject { ["role"] = "system", ["content"] = system },
        new JsonObject { ["role"] = "user", ["content"] = prompt });

    private async Task<JsonNode> CallAsync(Effective e, HttpMethod method, string url, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body != null) request.Content = JsonContent.Create(body);
        if (e.Key != null)
        {
            if (e.Id == "azure") request.Headers.TryAddWithoutValidation("api-key", e.Key);
            else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", e.Key);
        }
        using var response = await _http.CreateClient("ai").SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonNode? json = null;
        try { json = JsonNode.Parse(text); } catch (JsonException) { /* an HTML error page, for example */ }
        if (!response.IsSuccessStatusCode)
        {
            var error = (json as JsonObject)?["error"];
            throw new HttpRequestException((string?)((error as JsonObject)?["message"] ?? (error as JsonValue)) ?? $"HTTP {(int)response.StatusCode}", null, response.StatusCode);
        }
        return json as JsonObject ?? throw new AiException($"{Name(e)} didn't answer with JSON. Check the address.");
    }

    private static string Name(Effective e) => e.Id switch { "claude" => "Claude", "openai" => "OpenAI", "azure" => "Azure", _ => "Ollama" };

    /// <summary>Turns provider failures into something the user can act on.</summary>
    private static async Task<T> Guard<T>(Effective e, Func<Task<T>> call)
    {
        var name = Name(e);
        string ByStatus(HttpStatusCode? status, string detail) => status switch
        {
            HttpStatusCode.Unauthorized => $"{name} didn't accept the API key.",
            HttpStatusCode.Forbidden => $"This key isn't allowed to use {e.Model}. {detail}",
            HttpStatusCode.NotFound => e.Id == "azure" ? $"Azure has no deployment called {e.Model} at this address." : $"{name} couldn't find {e.Model}. {detail}",
            HttpStatusCode.TooManyRequests => $"{name} says you've hit a limit. {detail}",
            null => e.Id == "ollama" ? $"Can't reach Ollama at {e.BaseUrl}. Is it running?" : $"Can't reach {name} at {e.BaseUrl}.",
            _ => $"{name} returned an error: {detail}"
        };
        try { return await call(); }
        catch (AnthropicApiException ex) { throw new AiException(ByStatus(ex.StatusCode, ex.Message), ex); }
        catch (AnthropicIOException ex) { throw new AiException(ByStatus(null, ex.Message), ex); }
        catch (HttpRequestException ex) { throw new AiException(ByStatus(ex.StatusCode, ex.Message), ex); }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException) { throw new AiException($"{name} took too long to answer.", ex); }
    }
}

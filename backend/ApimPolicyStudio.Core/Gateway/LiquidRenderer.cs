using System.Globalization;
using System.Text.RegularExpressions;
using ApimPolicyStudio.Core.Gateway.Runtime;
using DotLiquid;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ApimPolicyStudio.Core.Gateway;

/// <summary>
/// set-body template="liquid" — APIM uses DotLiquid with C# naming, exposes `body` (the parsed
/// message) and `context`, and accepts .NET date format strings in the Date filter.
/// </summary>
public static class LiquidRenderer
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    private static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            Liquid.UseRubyDateFormat = false;
            Template.NamingConvention = new DotLiquid.NamingConventions.RubyNamingConvention();
            Template.RegisterFilter(typeof(ApimLiquidFilters));
            _initialized = true;
        }
    }

    // APIM filters are PascalCase (Date, Default, ...) but lower-case also works; normalise to Ruby style.
    private static readonly Regex FilterName = new(@"\|\s*([A-Za-z][A-Za-z0-9]*)", RegexOptions.Compiled);

    public static string Render(string template, GatewayContext context, MessageBody body)
    {
        EnsureInitialized();
        var normalized = FilterName.Replace(template, m => "| " + ToSnake(m.Groups[1].Value));
        var parsed = Template.Parse(normalized);

        var hash = new Hash
        {
            ["body"] = BodyToLiquid(body),
            ["context"] = ContextToLiquid(context)
        };

        return parsed.Render(new RenderParameters(CultureInfo.InvariantCulture)
        {
            LocalVariables = hash,
            ErrorsOutputMode = ErrorsOutputMode.Rethrow
        });
    }

    private static string ToSnake(string name)
    {
        var s = Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", "_$1").ToLowerInvariant();
        return s;
    }

    private static object? BodyToLiquid(MessageBody body)
    {
        var text = body.Text;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return ToLiquid(JToken.Parse(text));
        }
        catch (JsonException)
        {
            return text;
        }
    }

    private static Hash ContextToLiquid(GatewayContext ctx)
    {
        var request = new Hash
        {
            ["Method"] = ctx.Request.Method,
            ["Headers"] = Hash.FromDictionary(ctx.Request.Headers.ToDictionary(k => k.Key, v => (object)string.Join(",", v.Value))),
            ["MatchedParameters"] = Hash.FromDictionary(ctx.Request.MatchedParameters.ToDictionary(k => k.Key, v => (object)v.Value)),
            ["IpAddress"] = ctx.Request.IpAddress,
            ["Url"] = UrlToLiquid(ctx.Request.Url),
            ["OriginalUrl"] = UrlToLiquid(ctx.Request.OriginalUrl)
        };
        var response = new Hash
        {
            ["StatusCode"] = ctx.Response.StatusCode,
            ["StatusReason"] = ctx.Response.StatusReason,
            ["Headers"] = Hash.FromDictionary(ctx.Response.Headers.ToDictionary(k => k.Key, v => (object)string.Join(",", v.Value)))
        };
        var variables = new Hash();
        foreach (var (k, v) in ctx.Variables) variables[k] = ToLiquid(v);

        return new Hash
        {
            ["Request"] = request,
            ["Response"] = response,
            ["Variables"] = variables,
            ["RequestId"] = ctx.RequestId.ToString(),
            ["Timestamp"] = ctx.Timestamp,
            ["Api"] = ctx.Api == null ? null : new Hash { ["Name"] = ctx.Api.Name, ["Path"] = ctx.Api.Path, ["Id"] = ctx.Api.Id },
            ["Operation"] = ctx.Operation == null ? null : new Hash { ["Name"] = ctx.Operation.Name, ["Method"] = ctx.Operation.Method, ["UrlTemplate"] = ctx.Operation.UrlTemplate },
            ["Subscription"] = ctx.Subscription == null ? null : new Hash { ["Key"] = ctx.Subscription.Key, ["Name"] = ctx.Subscription.Name, ["Id"] = ctx.Subscription.Id }
        };
    }

    private static Hash UrlToLiquid(IUrl url) => new()
    {
        ["Scheme"] = url.Scheme,
        ["Host"] = url.Host,
        ["Port"] = url.Port,
        ["Path"] = url.Path,
        ["QueryString"] = url.QueryString,
        ["Query"] = Hash.FromDictionary(url.Query.ToDictionary(k => k.Key, v => (object)string.Join(",", v.Value)))
    };

    private static object? ToLiquid(object? value) => value switch
    {
        null => null,
        JObject o => o.Properties().Aggregate(new Hash(), (h, p) => { h[p.Name] = ToLiquid(p.Value); return h; }),
        JArray a => a.Select(ToLiquid).ToList(),
        JValue v => v.Type == JTokenType.Null ? null : v.Value,
        JToken t => t.ToString(Formatting.None),
        IResponse r => new Hash { ["StatusCode"] = r.StatusCode, ["StatusReason"] = r.StatusReason },
        _ => value
    };
}

public static class ApimLiquidFilters
{
    public static object Default(object input, object defaultValue)
        => input == null || input is string s && s.Length == 0 ? defaultValue : input;

    public static string Json(object input) => input switch
    {
        null => "null",
        Hash h => JsonConvert.SerializeObject(h.ToDictionary(k => k.Key, v => v.Value)),
        _ => JsonConvert.SerializeObject(input)
    };

    // APIM's Date filter takes .NET format strings ('yyyy-MM-ddTHH:mm:ss.fffffffK')
    public static string Date(object input, string format)
    {
        if (input == null) return string.Empty;
        DateTime dt;
        if (input is DateTime d) dt = d;
        else if (input is DateTimeOffset dto) dt = dto.UtcDateTime;
        else if (string.Equals(input.ToString(), "now", StringComparison.OrdinalIgnoreCase)) dt = DateTime.UtcNow;
        else if (!DateTime.TryParse(input.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
            return input.ToString() ?? string.Empty;
        return dt.ToString(format, CultureInfo.InvariantCulture);
    }

    public static string XmlEscape(object input) => System.Security.SecurityElement.Escape(input?.ToString() ?? string.Empty) ?? string.Empty;

    public static string UrlEncode(object input) => Uri.EscapeDataString(input?.ToString() ?? string.Empty);
}

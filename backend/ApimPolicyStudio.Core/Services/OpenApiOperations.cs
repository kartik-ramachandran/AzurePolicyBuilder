using ApimPolicyStudio.Core.Models;
using Newtonsoft.Json.Linq;
using YamlDotNet.Serialization;

namespace ApimPolicyStudio.Core.Services;

/// <summary>Reads APIM operations (operationId, method, urlTemplate) from an OpenAPI 2/3 spec in JSON or YAML.</summary>
public static class OpenApiOperations
{
    private static readonly string[] Methods = { "get", "put", "post", "delete", "options", "head", "patch", "trace" };

    public static List<Operation> Read(string? content, string? format = null)
    {
        var result = new List<Operation>();
        var spec = Parse(content);
        if (spec?["paths"] is not JObject paths) return result;

        foreach (var path in paths.Properties())
        {
            if (path.Value is not JObject item) continue;
            foreach (var method in Methods)
            {
                if (item[method] is not JObject op) continue;
                var id = (string?)op["operationId"] ?? $"{method}-{path.Name.Trim('/').Replace('/', '-').Replace("{", "").Replace("}", "")}";
                var query = (op["parameters"] as JArray ?? new JArray())
                    .Concat(item["parameters"] as JArray ?? new JArray())
                    .Where(p => (string?)p["in"] == "query" && (bool?)p["required"] == true)
                    .Select(p => (string?)p["name"])
                    .Where(n => !string.IsNullOrEmpty(n))
                    .ToList();
                var template = path.Name + (query.Count > 0 ? "?" + string.Join("&", query.Select(q => $"{q}={{{q}}}")) : "");
                result.Add(new Operation
                {
                    Name = id,
                    DisplayName = (string?)op["summary"] ?? id,
                    Method = method.ToUpperInvariant(),
                    UrlTemplate = template,
                    Description = (string?)op["description"]
                });
            }
        }
        return result;
    }

    /// <summary>Parses JSON or YAML into a JObject; returns null when it is neither.</summary>
    public static JObject? Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var text = content.TrimStart('\uFEFF').Trim();
        try
        {
            if (text.StartsWith('{')) return JObject.Parse(text);
            return JObject.Parse(YamlToJson(text));
        }
        catch
        {
            return null;
        }
    }

    public static string YamlToJson(string yaml)
    {
        var deserializer = new DeserializerBuilder().Build();
        var graph = deserializer.Deserialize<object>(new StringReader(yaml));
        return JToken.FromObject(Normalize(graph, 0, new Budget())!).ToString(Newtonsoft.Json.Formatting.Indented);
    }

    // An alias can point back at its own parent, or repeat a list inside a list inside a list. Either way a
    // tiny file would never finish, and running out of stack ends the whole process, so both are refused.
    private const int MaxDepth = 200;
    private const int MaxNodes = 2_000_000;
    private sealed class Budget { public int Used; }

    // YamlDotNet yields Dictionary<object, object> and scalar strings; convert to JSON-friendly types
    private static object? Normalize(object? node, int depth, Budget budget)
    {
        if (depth > MaxDepth || ++budget.Used > MaxNodes)
            throw new InvalidDataException("This YAML refers back to itself, or is nested too deeply to read.");
        return node switch
        {
            IDictionary<object, object> map => map.ToDictionary(kv => KeyOf(kv.Key), kv => Normalize(kv.Value, depth + 1, budget)),
            IList<object> list => list.Select(item => Normalize(item, depth + 1, budget)).ToList(),
            _ => Scalar(node)
        };
    }

    private static string KeyOf(object key) => key as string ?? throw new InvalidDataException("This YAML uses a list or an object as a name, which can't be read.");

    private static object? Scalar(object? node) => node switch
    {
        string s when bool.TryParse(s, out var b) => b,
        string s when long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var l) && !s.StartsWith('0') || s == "0" => long.Parse(s, System.Globalization.CultureInfo.InvariantCulture),
        string s when s.Contains('.') && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && !s.EndsWith('.') => d,
        string s when s is "null" or "~" => null,
        _ => node
    };
}

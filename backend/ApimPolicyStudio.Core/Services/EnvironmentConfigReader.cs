using ApimPolicyStudio.Core.Models;
using Newtonsoft.Json.Linq;

namespace ApimPolicyStudio.Core.Services;

public sealed class EnvironmentConfig
{
    public string? ApimServiceName { get; set; }
    public Dictionary<string, string> NamedValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Backends { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> ProductApis { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Apis { get; set; } = new();
}

/// <summary>
/// Reads the APIOps publisher overrides (Pipeline/Global/configuration.&lt;env&gt;.yaml): per-environment
/// named values, backend URLs and the product/API filter the run-publisher-with-env action applies.
/// The gateway uses them so a local run sees the same values the UAT publish would.
/// </summary>
public static class EnvironmentConfigReader
{
    public static EnvironmentConfig Parse(string yaml)
    {
        var json = JObject.Parse(OpenApiOperations.YamlToJson(yaml));
        var config = new EnvironmentConfig { ApimServiceName = (string?)json["apimServiceName"] };

        foreach (var nv in json["namedValues"] as JArray ?? new JArray())
        {
            var name = (string?)nv["name"];
            var props = nv["properties"];
            var value = props?["value"];
            if (string.IsNullOrEmpty(name) || value == null || value.Type == JTokenType.Null) continue;
            var text = value.Type == JTokenType.String ? (string)value! : value.ToString(Newtonsoft.Json.Formatting.None);
            config.NamedValues[name] = text;
            var display = (string?)props?["displayName"];
            if (!string.IsNullOrEmpty(display)) config.NamedValues[display] = text;
        }

        foreach (var b in json["backends"] as JArray ?? new JArray())
        {
            var name = (string?)b["name"];
            var url = (string?)b["properties"]?["url"];
            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url)) config.Backends[name] = url;
        }

        foreach (var p in json["products"] as JArray ?? new JArray())
        {
            var name = (string?)p["name"];
            if (string.IsNullOrEmpty(name)) continue;
            config.ProductApis[name] = (p["apis"] as JArray ?? new JArray()).Select(a => (string?)a["name"] ?? (string?)a).Where(a => a != null).Select(a => a!).ToList();
        }

        foreach (var a in json["apis"] as JArray ?? new JArray())
        {
            var name = (string?)a["name"] ?? (string?)a;
            if (!string.IsNullOrEmpty(name)) config.Apis.Add(name);
        }

        return config;
    }

    /// <summary>
    /// Mirrors the run-publisher-with-env filter exactly: only when the config has a non-empty
    /// <c>products</c> section, API and product folders not listed there are deleted before publishing.
    /// </summary>
    public static (List<string> PublishedApis, List<string> PublishedProducts) Scope(ApimProject project, EnvironmentConfig config)
    {
        if (config.ProductApis.Count == 0)
        {
            return (project.Apis.Select(a => a.Name).ToList(), project.Products.Select(p => p.Name).ToList());
        }
        var apis = config.ProductApis.Values.SelectMany(v => v).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return (apis, config.ProductApis.Keys.ToList());
    }
}

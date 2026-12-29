using System.Text.RegularExpressions;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Gateway;

public sealed record RouteMatch(ApiDefinition Api, Operation Operation, Dictionary<string, string> Parameters, string RemainingPath, string? VersionSegment);

/// <summary>
/// Matches an incoming path to API + operation the way APIM does: longest API path wins
/// (including the version segment for Segment-versioned APIs), then operations are scored by
/// literal segments so <c>/planets/status</c> beats <c>/planets/{planetId}</c>.
/// </summary>
public static class OperationRouter
{
    public static RouteMatch? Match(ApimProject project, string method, string path, IReadOnlyDictionary<string, string[]> headers,
        IReadOnlyDictionary<string, string[]> query, out string? failure)
    {
        failure = null;
        var clean = "/" + path.Trim('/');
        var candidates = new List<(ApiDefinition Api, string Remaining, string? Version)>();

        foreach (var api in project.Apis.Where(a => a.IsCurrent))
        {
            var apiPath = "/" + (api.Path ?? string.Empty).Trim('/');
            var versionSet = FindVersionSet(project, api);
            var scheme = versionSet?.VersioningScheme ?? "Segment";
            var hasVersion = !string.IsNullOrEmpty(api.ApiVersion) && versionSet != null;

            if (hasVersion && scheme.Equals("Segment", StringComparison.OrdinalIgnoreCase))
            {
                var prefix = (apiPath == "/" ? "" : apiPath) + "/" + api.ApiVersion;
                if (StartsWithSegment(clean, prefix)) candidates.Add((api, clean[prefix.Length..], api.ApiVersion));
                continue;
            }

            if (!StartsWithSegment(clean, apiPath == "/" ? "" : apiPath)) continue;
            var remaining = apiPath == "/" ? clean : clean[apiPath.Length..];

            if (hasVersion && scheme.Equals("Header", StringComparison.OrdinalIgnoreCase))
            {
                var header = versionSet!.VersionHeaderName ?? "api-version";
                if (!headers.TryGetValue(header, out var v) || !v.Contains(api.ApiVersion, StringComparer.OrdinalIgnoreCase)) continue;
            }
            else if (hasVersion && scheme.Equals("Query", StringComparison.OrdinalIgnoreCase))
            {
                var name = versionSet!.VersionQueryName ?? "api-version";
                if (!query.TryGetValue(name, out var v) || !v.Contains(api.ApiVersion, StringComparer.OrdinalIgnoreCase)) continue;
            }
            candidates.Add((api, remaining, hasVersion ? api.ApiVersion : null));
        }

        if (candidates.Count == 0)
        {
            failure = $"No API matches '{clean}'. Loaded API paths: " +
                      string.Join(", ", project.Apis.Select(a => "/" + a.Path.Trim('/') + (string.IsNullOrEmpty(a.ApiVersion) ? "" : "/" + a.ApiVersion)));
            return null;
        }

        // Longest matched API path first, like the gateway
        foreach (var (api, remaining, version) in candidates.OrderBy(c => c.Remaining.Length))
        {
            var rel = string.IsNullOrEmpty(remaining) ? "/" : remaining;
            RouteMatch? best = null;
            var bestScore = -1;
            foreach (var op in api.Operations.Where(o => string.Equals(o.Method, method, StringComparison.OrdinalIgnoreCase)))
            {
                if (TryMatchTemplate(op.UrlTemplate, rel, query, out var parameters, out var score) && score > bestScore)
                {
                    best = new RouteMatch(api, op, parameters, rel, version);
                    bestScore = score;
                }
            }
            if (best != null) return best;
        }

        var top = candidates.OrderBy(c => c.Remaining.Length).First();
        var allowed = top.Api.Operations.Where(o => TryMatchTemplate(o.UrlTemplate, string.IsNullOrEmpty(top.Remaining) ? "/" : top.Remaining, query, out _, out _))
            .Select(o => o.Method.ToUpperInvariant()).Distinct().ToList();
        failure = allowed.Count > 0
            ? $"API '{top.Api.Name}' has no {method} operation for '{top.Remaining}' (allowed: {string.Join(", ", allowed)})."
            : $"API '{top.Api.Name}' matched, but no operation template matches '{top.Remaining}'.";
        return null;
    }

    public static VersionSet? FindVersionSet(ApimProject project, ApiDefinition api)
    {
        if (string.IsNullOrEmpty(api.ApiVersionSetId)) return null;
        var id = api.ApiVersionSetId.TrimEnd('/');
        var name = id[(id.LastIndexOf('/') + 1)..];
        return project.VersionSets.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool StartsWithSegment(string path, string prefix)
    {
        if (prefix.Length == 0) return true;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return path.Length == prefix.Length || path[prefix.Length] == '/';
    }

    private static readonly Regex Param = new(@"^\{([^}*]+)(\*)?\}$", RegexOptions.Compiled);

    /// <summary>Score = 10 per literal segment + 1 per parameter, so specific templates win.</summary>
    public static bool TryMatchTemplate(string template, string path, IReadOnlyDictionary<string, string[]> query,
        out Dictionary<string, string> parameters, out int score)
    {
        parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        score = 0;

        var tpl = template ?? "/";
        var tplQuery = string.Empty;
        var q = tpl.IndexOf('?');
        if (q >= 0)
        {
            tplQuery = tpl[(q + 1)..];
            tpl = tpl[..q];
        }

        var tSegs = tpl.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var pSegs = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);

        var i = 0;
        for (; i < tSegs.Length; i++)
        {
            var m = Param.Match(tSegs[i]);
            if (m.Success && m.Groups[2].Success)
            {
                // Wildcard {*rest} swallows the remainder
                parameters[m.Groups[1].Value] = string.Join("/", pSegs.Skip(i).Select(Uri.UnescapeDataString));
                score += 1;
                i = pSegs.Length;
                break;
            }
            if (i >= pSegs.Length) return false;
            if (m.Success)
            {
                parameters[m.Groups[1].Value] = Uri.UnescapeDataString(pSegs[i]);
                score += 1;
            }
            else if (tSegs[i].Contains('{'))
            {
                // Mixed literal + parameter segment, e.g. "file.{ext}"
                var pattern = "^" + Regex.Replace(Regex.Escape(tSegs[i]), @"\\\{([^}]+)\}", "(?<$1>[^/]+)") + "$";
                var mm = Regex.Match(pSegs[i], pattern, RegexOptions.IgnoreCase);
                if (!mm.Success) return false;
                foreach (var g in Regex.Matches(tSegs[i], @"\{([^}]+)\}").Select(x => x.Groups[1].Value)) parameters[g] = mm.Groups[g].Value;
                score += 5;
            }
            else
            {
                if (!string.Equals(tSegs[i], pSegs[i], StringComparison.OrdinalIgnoreCase)) return false;
                score += 10;
            }
        }
        if (i < pSegs.Length) return false;

        // Template query parameters (e.g. /search?q={q}) are required in APIM
        foreach (var pair in tplQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            var key = idx < 0 ? pair : pair[..idx];
            if (!query.TryGetValue(key, out var v) || v.Length == 0) return false;
            var tv = idx < 0 ? string.Empty : pair[(idx + 1)..];
            var pm = Param.Match(tv);
            if (pm.Success) parameters[pm.Groups[1].Value] = v[0];
            score += 2;
        }
        return true;
    }
}

using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApimPolicyStudio.Core.Gateway;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Services;

public sealed class DriftItem
{
    public string Kind { get; set; } = string.Empty;   // api | operation | product | named value | fragment | backend | global policy
    public string Name { get; set; } = string.Empty;
    /// <summary>only-local | only-live | changed</summary>
    public string Status { get; set; } = string.Empty;
    public List<string> Fields { get; set; } = new();
    public string? Local { get; set; }
    public string? Live { get; set; }
}

public sealed class DriftReport
{
    public string ServiceName { get; set; } = string.Empty;
    public DateTime ComparedAt { get; set; } = DateTime.UtcNow;
    public List<DriftItem> Items { get; set; } = new();
    public int InSync { get; set; }
    public List<string> Notes { get; set; } = new();
}

public sealed class CoverageRow
{
    public string Policy { get; set; } = string.Empty;
    public int Uses { get; set; }
    public int Documents { get; set; }
    public string Support { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public List<string> Where { get; set; } = new();
}

public sealed class FragmentUsage
{
    public string Fragment { get; set; } = string.Empty;
    public bool Exists { get; set; }
    public List<string> UsedBy { get; set; } = new();
    public List<string> Includes { get; set; } = new();
}

/// <summary>Project-level analysis: drift vs a live instance, policy coverage, fragment graph.</summary>
public sealed class ProjectAnalysisService
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    // ───────────────────────── drift ─────────────────────────

    public DriftReport Compare(ApimProject local, ApimProject live, string serviceName, IEnumerable<string>? scopeApis = null)
    {
        var report = new DriftReport { ServiceName = serviceName };
        var scope = scopeApis?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var liveApis = live.Apis.Where(a => scope == null || scope.Contains(a.Name)).ToList();

        Diff(report, "global policy", new[] { ("policy", local.GlobalPolicy) }, new[] { ("policy", live.GlobalPolicy) }, x => x.Item1,
            (a, b) => PolicyEq(a.Item2, b.Item2) ? new List<string>() : new List<string> { "policy.xml" }, x => x.Item2);

        Diff(report, "api", local.Apis, liveApis, a => a.Name, (a, b) =>
        {
            var f = new List<string>();
            if (!Eq(a.DisplayName, b.DisplayName)) f.Add("displayName");
            if (!Eq(a.Path, b.Path)) f.Add("path");
            if (!Eq(a.ApiVersion, b.ApiVersion)) f.Add("apiVersion");
            if (a.SubscriptionRequired != b.SubscriptionRequired) f.Add("subscriptionRequired");
            if (!Eq(a.ServiceUrl, b.ServiceUrl)) f.Add("serviceUrl (expected to differ per environment if set by config)");
            if (!PolicyEq(a.Policy, b.Policy)) f.Add("policy.xml");
            return f;
        }, a => a.Policy);

        foreach (var api in local.Apis)
        {
            var liveApi = liveApis.FirstOrDefault(x => Eq(x.Name, api.Name));
            if (liveApi == null) continue;
            Diff(report, "operation", api.Operations, liveApi.Operations, o => $"{api.Name}/{o.Name}", (a, b) =>
            {
                var f = new List<string>();
                if (!Eq(a.Method, b.Method)) f.Add("method");
                if (!Eq(TemplatePath(a.UrlTemplate), TemplatePath(b.UrlTemplate))) f.Add("urlTemplate");
                if (!PolicyEq(a.Policy, b.Policy)) f.Add("policy.xml");
                return f;
            }, o => o.Policy);
        }

        Diff(report, "product", local.Products, live.Products, p => p.Name, (a, b) =>
        {
            var f = new List<string>();
            if (!Eq(a.DisplayName, b.DisplayName)) f.Add("displayName");
            if (a.SubscriptionRequired != b.SubscriptionRequired) f.Add("subscriptionRequired");
            if (a.ApprovalRequired != b.ApprovalRequired) f.Add("approvalRequired");
            if (a.Published != b.Published) f.Add("state");
            if (!PolicyEq(a.Policy, b.Policy)) f.Add("policy.xml");
            return f;
        }, p => p.Policy);

        Diff(report, "fragment", local.PolicyFragments, live.PolicyFragments, f => f.Name, (a, b) =>
            PolicyEq(a.PolicyContent, b.PolicyContent) ? new List<string>() : new List<string> { "policy.xml" }, f => f.PolicyContent);

        Diff(report, "named value", local.NamedValues, live.NamedValues, n => n.Name, (a, b) =>
        {
            var f = new List<string>();
            if (!Eq(a.DisplayName, b.DisplayName)) f.Add("displayName");
            if (a.Secret != b.Secret) f.Add("secret");
            // Values are environment-specific (set by configuration.<env>.yaml) and secrets are never returned
            return f;
        }, _ => null);

        Diff(report, "backend", local.Backends, live.Backends, b => b.Name, (a, b) =>
            Eq(a.Protocol, b.Protocol) ? new List<string>() : new List<string> { "protocol" }, _ => null);

        report.Notes.Add("Named value values and backend URLs aren't compared — the pipeline sets them per environment from configuration.<env>.yaml.");
        if (scope != null) report.Notes.Add($"Only APIs published to this environment were compared ({scope.Count}).");
        return report;
    }

    private static void Diff<T>(DriftReport report, string kind, IEnumerable<T> local, IEnumerable<T> live, Func<T, string> key,
        Func<T, T, List<string>> compare, Func<T, string?> content)
    {
        var l = local.GroupBy(key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var r = live.GroupBy(key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var (k, a) in l)
        {
            if (!r.TryGetValue(k, out var b))
            {
                report.Items.Add(new DriftItem { Kind = kind, Name = k, Status = "only-local", Local = content(a) });
                continue;
            }
            var fields = compare(a, b);
            if (fields.Count == 0) report.InSync++;
            else report.Items.Add(new DriftItem { Kind = kind, Name = k, Status = "changed", Fields = fields, Local = content(a), Live = content(b) });
        }
        foreach (var (k, b) in r)
        {
            if (!l.ContainsKey(k)) report.Items.Add(new DriftItem { Kind = kind, Name = k, Status = "only-live", Live = content(b) });
        }
    }

    private static bool Eq(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    private static string TemplatePath(string t) => t.Split('?')[0].TrimEnd('/');

    /// <summary>Semantic comparison: ignores comments, whitespace and attribute order, like a reviewer would.</summary>
    public static bool PolicyEq(string? a, string? b)
    {
        var na = Canonical(a);
        var nb = Canonical(b);
        return na == nb;
    }

    private static string Canonical(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return string.Empty;
        try
        {
            var doc = ApimXml.Parse(xml, LoadOptions.None);
            doc.DescendantNodes().OfType<XComment>().ToList().ForEach(c => c.Remove());
            var root = Sort(doc.Root!);
            return Whitespace.Replace(root.ToString(SaveOptions.DisableFormatting), " ");
        }
        catch
        {
            return Whitespace.Replace(xml, " ").Trim();
        }
    }

    private static XElement Sort(XElement e) => new(e.Name,
        e.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal),
        e.Nodes().Select(n => n is XElement c ? Sort(c) : n is XText t ? new XText(Whitespace.Replace(t.Value, " ").Trim()) : n));

    // ───────────────────────── coverage ─────────────────────────

    public List<CoverageRow> Coverage(ApimProject project)
    {
        var rows = new Dictionary<string, CoverageRow>(StringComparer.Ordinal);
        foreach (var (where, xml) in PolicyDocuments(project))
        {
            XDocument doc;
            try { doc = ApimXml.Parse(xml, LoadOptions.None); }
            catch { continue; }
            var seenInDoc = new HashSet<string>();
            foreach (var el in doc.Root!.Descendants())
            {
                var name = el.Name.LocalName;
                if (name is "inbound" or "backend" or "outbound" or "on-error" or "base") continue;
                var info = PolicyCatalog.Get(name);
                if (info == null && PolicyCatalog.ChildElements.Contains(name)) continue;
                if (info?.Level == SupportLevel.Structural) continue;
                if (!rows.TryGetValue(name, out var row))
                {
                    row = new CoverageRow
                    {
                        Policy = name,
                        Support = info?.Level.ToString() ?? "Unknown",
                        Note = info?.Note ?? "Not an APIM policy the studio recognises."
                    };
                    rows[name] = row;
                }
                row.Uses++;
                if (seenInDoc.Add(name))
                {
                    row.Documents++;
                    if (row.Where.Count < 50) row.Where.Add(where);
                }
            }
        }
        return rows.Values.OrderByDescending(r => r.Uses).ToList();
    }

    public static IEnumerable<(string Where, string Xml)> PolicyDocuments(ApimProject project)
    {
        if (!string.IsNullOrWhiteSpace(project.GlobalPolicy)) yield return ("global", project.GlobalPolicy);
        foreach (var p in project.Products.Where(p => !string.IsNullOrWhiteSpace(p.Policy))) yield return ($"product:{p.Name}", p.Policy!);
        foreach (var api in project.Apis)
        {
            if (!string.IsNullOrWhiteSpace(api.Policy)) yield return ($"api:{api.Name}", api.Policy);
            foreach (var op in api.Operations.Where(o => !string.IsNullOrWhiteSpace(o.Policy))) yield return ($"operation:{api.Name}/{op.Name}", op.Policy!);
        }
        foreach (var f in project.PolicyFragments.Where(f => !string.IsNullOrWhiteSpace(f.PolicyContent))) yield return ($"fragment:{f.Name}", f.PolicyContent);
    }

    // ───────────────────────── fragment graph ─────────────────────────

    private static readonly Regex Include = new(@"<include-fragment\s+fragment-id\s*=\s*""([^""]+)""", RegexOptions.Compiled);

    public List<FragmentUsage> FragmentUsages(ApimProject project)
    {
        var map = project.PolicyFragments.ToDictionary(f => f.Name, f => new FragmentUsage { Fragment = f.Name, Exists = true }, StringComparer.OrdinalIgnoreCase);
        foreach (var (where, xml) in PolicyDocuments(project))
        {
            foreach (Match m in Include.Matches(xml))
            {
                var id = m.Groups[1].Value;
                if (!map.TryGetValue(id, out var usage))
                {
                    usage = new FragmentUsage { Fragment = id, Exists = false };
                    map[id] = usage;
                }
                if (where.StartsWith("fragment:"))
                {
                    var parent = where["fragment:".Length..];
                    if (map.TryGetValue(parent, out var p) && !p.Includes.Contains(id)) p.Includes.Add(id);
                }
                if (!usage.UsedBy.Contains(where)) usage.UsedBy.Add(where);
            }
        }
        return map.Values.OrderByDescending(u => u.UsedBy.Count).ThenBy(u => u.Fragment).ToList();
    }
}

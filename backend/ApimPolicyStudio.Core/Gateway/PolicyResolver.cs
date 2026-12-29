using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Gateway;

/// <summary>Where a policy element came from, attached to every element of an effective policy.</summary>
public sealed record PolicyOrigin(string Scope, string? Fragment, int Line);

public sealed class EffectivePolicy
{
    public required XElement Root { get; init; }
    public List<string> MissingNamedValues { get; init; } = new();
    public List<string> MissingFragments { get; init; } = new();
    public List<string> UsedNamedValues { get; init; } = new();
    public List<string> UsedFragments { get; init; } = new();
    public List<string> Errors { get; init; } = new();
    public List<string> ScopeChain { get; init; } = new();

    public string ToXml()
    {
        return ApimXml.ToRaw(Unwrap(new XElement(Root))).Replace("\r", "");
    }

    /// <summary>Replaces studio-fragment wrappers with their children for the plain XML view.</summary>
    private static XElement Unwrap(XElement root)
    {
        foreach (var f in root.Descendants("studio-fragment").Reverse().ToList())
        {
            f.ReplaceWith(f.Nodes());
        }
        return root;
    }

    /// <summary>XML with a scope comment before each top-level policy in a section.</summary>
    public string ToAnnotatedXml()
    {
        var sb = new System.Text.StringBuilder();
        void Line(string s) => sb.Append(s).Append('\n');
        Line("<policies>");
        foreach (var section in Root.Elements())
        {
            Line($"  <{section.Name.LocalName}>");
            string? last = null;
            foreach (var el in section.Elements())
            {
                var origin = el.Annotation<PolicyOrigin>();
                var label = origin == null ? "?" : origin.Scope;
                if (label != last)
                {
                    Line($"    <!-- ── from {label} ── -->");
                    last = label;
                }
                WriteAnnotated(el, "    ", Line);
            }
            Line($"  </{section.Name.LocalName}>");
        }
        Line("</policies>");
        return sb.ToString();
    }

    private static void WriteAnnotated(XElement el, string indent, Action<string> line)
    {
        if (el.Name.LocalName == "studio-fragment")
        {
            var id = el.Attribute("id")?.Value;
            line($"{indent}<!-- include-fragment {id} ▼ -->");
            foreach (var child in el.Elements()) WriteAnnotated(child, indent + "  ", line);
            line($"{indent}<!-- ▲ end {id} -->");
            return;
        }
        if (el.Descendants("studio-fragment").Any())
        {
            // A choose/when that contains an inlined fragment: write the shell by hand
            var attrs = string.Concat(el.Attributes().Select(a => $" {a.Name.LocalName}=\"{a.Value}\""));
            line($"{indent}<{el.Name.LocalName}{attrs}>");
            foreach (var child in el.Elements()) WriteAnnotated(child, indent + "    ", line);
            line($"{indent}</{el.Name.LocalName}>");
            return;
        }
        foreach (var l in ApimXml.ToRaw(el).Replace("\r", "").Split('\n')) line(indent + l);
    }
}

/// <summary>
/// Builds the policy APIM actually executes for one operation: global → product → API → operation,
/// with each scope's &lt;base /&gt; replaced by the enclosing scope's section, fragments inlined and
/// named values substituted — the same composition the gateway performs.
/// </summary>
public sealed class PolicyResolver
{
    public static readonly string[] Sections = { "inbound", "backend", "outbound", "on-error" };

    // Named values are referenced as {{display-name}}; liquid placeholders contain dots/spaces and are left alone.
    private static readonly Regex NamedValueRef = new(@"\{\{([A-Za-z0-9_\-]+)\}\}", RegexOptions.Compiled);
    private static readonly Regex NamedValueRefLoose = new(@"\{\{([A-Za-z0-9_.\-]+)\}\}", RegexOptions.Compiled);

    public EffectivePolicy Resolve(ApimProject project, ApiDefinition? api, Operation? operation, Product? product,
        IReadOnlyDictionary<string, string?> namedValues)
    {
        var errors = new List<string>();
        var missingNv = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedNv = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingFragments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedFragments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var chain = new List<(string Scope, string? Xml)>
        {
            ("global", project.GlobalPolicy),
        };
        if (product != null) chain.Add(($"product:{product.Name}", product.Policy));
        if (api != null) chain.Add(($"api:{api.Name}", api.Policy));
        if (operation != null) chain.Add(($"operation:{operation.Name}", operation.Policy));

        // Start with the platform default: the global scope's <base/> in <backend> means forward-request.
        var current = Sections.ToDictionary(s => s, s => new List<XElement>());
        current["backend"].Add(Tag(new XElement("forward-request"), new PolicyOrigin("platform", null, 0)));

        foreach (var (scope, xml) in chain)
        {
            if (string.IsNullOrWhiteSpace(xml)) continue; // no document == every section is <base/>

            var substituted = SubstituteNamedValues(xml, namedValues, usedNv, missingNv);
            XDocument doc;
            try
            {
                doc = ApimXml.Parse(substituted, LoadOptions.SetLineInfo);
            }
            catch (XmlException ex)
            {
                errors.Add($"{scope}: policy XML is invalid — {ex.Message}");
                continue;
            }

            if (doc.Root?.Name.LocalName != "policies")
            {
                errors.Add($"{scope}: root element must be <policies>.");
                continue;
            }

            var next = new Dictionary<string, List<XElement>>();
            foreach (var section in Sections)
            {
                var sectionEl = doc.Root.Element(section);
                if (sectionEl == null)
                {
                    next[section] = current[section]; // section omitted → inherit unchanged
                    continue;
                }

                var items = new List<XElement>();
                foreach (var child in sectionEl.Elements())
                {
                    if (child.Name.LocalName == "base")
                    {
                        items.AddRange(current[section].Select(CloneWithOrigin));
                        continue;
                    }
                    items.Add(Expand(child, scope, null, project, namedValues, usedNv, missingNv, usedFragments, missingFragments, errors, depth: 0));
                }
                next[section] = items;
            }
            current = next;
        }

        var root = new XElement("policies", Sections.Select(s => new XElement(s, current[s])));
        return new EffectivePolicy
        {
            Root = root,
            Errors = errors,
            MissingNamedValues = missingNv.OrderBy(x => x).ToList(),
            UsedNamedValues = usedNv.OrderBy(x => x).ToList(),
            MissingFragments = missingFragments.OrderBy(x => x).ToList(),
            UsedFragments = usedFragments.OrderBy(x => x).ToList(),
            ScopeChain = chain.Select(c => c.Scope + (string.IsNullOrWhiteSpace(c.Xml) ? " (no policy)" : "")).ToList()
        };
    }

    private static XElement Expand(XElement element, string scope, string? fragment, ApimProject project,
        IReadOnlyDictionary<string, string?> namedValues, HashSet<string> usedNv, HashSet<string> missingNv,
        HashSet<string> usedFragments, HashSet<string> missingFragments, List<string> errors, int depth)
    {
        var line = ((IXmlLineInfo)element).HasLineInfo() ? ((IXmlLineInfo)element).LineNumber : 0;
        var origin = new PolicyOrigin(scope, fragment, line);

        if (element.Name.LocalName == "include-fragment")
        {
            var id = element.Attribute("fragment-id")?.Value ?? string.Empty;
            var def = project.PolicyFragments.FirstOrDefault(f => string.Equals(f.Name, id, StringComparison.OrdinalIgnoreCase));
            if (def == null || depth > 10)
            {
                missingFragments.Add(id);
                // Keep the element; the executor reports it as a runtime error like APIM would refuse to save
                return Tag(new XElement(element), origin);
            }

            usedFragments.Add(def.Name);
            XElement fragRoot;
            try
            {
                fragRoot = ApimXml.Parse(SubstituteNamedValues(def.PolicyContent, namedValues, usedNv, missingNv), LoadOptions.SetLineInfo).Root!;
            }
            catch (XmlException ex)
            {
                errors.Add($"fragment {def.Name}: invalid XML — {ex.Message}");
                return Tag(new XElement(element), origin);
            }

            // A fragment inlines as a transparent group so it can appear anywhere a single policy can
            var group = new XElement("studio-fragment", new XAttribute("id", def.Name));
            foreach (var child in fragRoot.Elements())
            {
                group.Add(Expand(child, scope, def.Name, project, namedValues, usedNv, missingNv, usedFragments, missingFragments, errors, depth + 1));
            }
            return Tag(group, origin);
        }

        var copy = new XElement(element.Name, element.Attributes());
        foreach (var node in element.Nodes())
        {
            copy.Add(node is XElement child
                ? Expand(child, scope, fragment, project, namedValues, usedNv, missingNv, usedFragments, missingFragments, errors, depth)
                : node is XComment ? null : CloneNode(node));
        }
        return Tag(copy, origin);
    }

    private static XNode CloneNode(XNode node) => node switch
    {
        XCData c => new XCData(c.Value),
        XText t => new XText(t.Value),
        _ => node
    };

    private static XElement CloneWithOrigin(XElement element)
    {
        var copy = new XElement(element.Name, element.Attributes());
        foreach (var node in element.Nodes())
        {
            copy.Add(node is XElement child ? CloneWithOrigin(child) : CloneNode(node));
        }
        var origin = element.Annotation<PolicyOrigin>();
        if (origin != null) copy.AddAnnotation(origin);
        return copy;
    }

    private static XElement Tag(XElement element, PolicyOrigin origin)
    {
        if (element.Annotation<PolicyOrigin>() == null) element.AddAnnotation(origin);
        return element;
    }

    public static string SubstituteNamedValues(string xml, IReadOnlyDictionary<string, string?> namedValues,
        HashSet<string>? used = null, HashSet<string>? missing = null)
    {
        return NamedValueRefLoose.Replace(xml, m =>
        {
            var key = m.Groups[1].Value;
            if (namedValues.TryGetValue(key, out var value))
            {
                used?.Add(key);
                if (value == null)
                {
                    missing?.Add(key);
                    return m.Value;
                }
                return System.Security.SecurityElement.Escape(value) ?? string.Empty;
            }
            // Dotted references are liquid ({{body.x}}); plain identifiers are missing named values
            if (NamedValueRef.IsMatch(m.Value)) missing?.Add(key);
            return m.Value;
        });
    }

    /// <summary>Named values keyed by display name (how policies reference them) and by name.</summary>
    public static Dictionary<string, string?> BuildNamedValueLookup(IEnumerable<NamedValue> values,
        IReadOnlyDictionary<string, string>? overrides = null)
    {
        var lookup = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var nv in values)
        {
            string? value = overrides != null && (overrides.TryGetValue(nv.Name, out var o) || overrides.TryGetValue(nv.DisplayName, out o))
                ? o
                : nv.Secret || string.IsNullOrEmpty(nv.Value) ? (nv.Secret ? null : nv.Value) : nv.Value;
            if (!string.IsNullOrEmpty(nv.DisplayName)) lookup[nv.DisplayName] = value;
            if (!string.IsNullOrEmpty(nv.Name)) lookup.TryAdd(nv.Name, value);
        }
        if (overrides != null)
        {
            foreach (var (k, v) in overrides) lookup.TryAdd(k, v);
        }
        return lookup;
    }
}

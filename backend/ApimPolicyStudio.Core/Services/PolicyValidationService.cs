using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ApimPolicyStudio.Core.Gateway;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Services;

/// <summary>
/// Validates policy XML the way APIM does on save: rawxml parsing (C# inside expressions is not
/// XML-escaped), element placement, required attributes and enum values from the policy catalog,
/// and every @(...) / @{...} compiled with Roslyn against the APIM context and .NET allow-list.
/// </summary>
public class PolicyValidationService
{
    private static readonly string[] Sections = { "inbound", "backend", "outbound", "on-error" };

    // Policies APIM only accepts in certain sections
    private static readonly Dictionary<string, string[]> AllowedSections = new()
    {
        ["forward-request"] = new[] { "backend" },
        ["validate-jwt"] = new[] { "inbound" },
        ["cors"] = new[] { "inbound" },
        ["ip-filter"] = new[] { "inbound" },
        ["rate-limit"] = new[] { "inbound" },
        ["rate-limit-by-key"] = new[] { "inbound" },
        ["quota"] = new[] { "inbound" },
        ["quota-by-key"] = new[] { "inbound" },
        ["check-header"] = new[] { "inbound" },
        ["rewrite-uri"] = new[] { "inbound" },
        ["set-backend-service"] = new[] { "inbound", "backend" },
        ["cache-lookup"] = new[] { "inbound" },
        ["cache-store"] = new[] { "outbound" },
        ["authentication-managed-identity"] = new[] { "inbound" },
        ["authentication-basic"] = new[] { "inbound" },
        ["authentication-certificate"] = new[] { "inbound" },
        ["mock-response"] = new[] { "inbound", "on-error" },
        ["set-method"] = new[] { "inbound", "on-error" },
        ["limit-concurrency"] = new[] { "inbound", "backend", "outbound", "on-error" }
    };

    private static readonly Regex NamedValueRef = new(@"\{\{([A-Za-z0-9_\-]+)\}\}", RegexOptions.Compiled);

    private readonly ExpressionEngine _expressions;

    public PolicyValidationService(ExpressionEngine expressions)
    {
        _expressions = expressions;
    }

    public Task<ValidationResult> ValidatePolicyAsync(string xml) => Task.FromResult(Validate(xml, null));

    /// <summary>Validates with knowledge of the project: unknown fragments, unknown backends, missing named values.</summary>
    /// <param name="isGlobalScope">The global (All APIs) policy has no parent scope, so a missing &lt;base /&gt; is expected there.</param>
    public ValidationResult Validate(string xml, ApimProject? project, bool isGlobalScope = false)
    {
        var result = new ValidationResult();
        if (string.IsNullOrWhiteSpace(xml))
        {
            result.Errors.Add(new ValidationError { Line = 1, Column = 1, Message = "Policy is empty." });
            return result;
        }

        XDocument doc;
        try
        {
            doc = ApimXml.Parse(xml);
        }
        catch (XmlException ex)
        {
            result.Errors.Add(new ValidationError { Line = ex.LineNumber, Column = ex.LinePosition, Message = $"XML parsing error: {ex.Message}" });
            return result;
        }

        var root = doc.Root!;
        var isFragment = root.Name.LocalName == "fragment";
        if (root.Name.LocalName != "policies" && !isFragment)
        {
            Error(result, root, "Root element must be <policies> (or <fragment> for a policy fragment).");
            return result;
        }

        if (isFragment)
        {
            foreach (var child in root.Elements()) ValidateElement(child, null, result, project);
        }
        else
        {
            foreach (var section in root.Elements())
            {
                var name = section.Name.LocalName;
                if (!Sections.Contains(name))
                {
                    Error(result, section, $"Unexpected section <{name}>. Allowed: {string.Join(", ", Sections)}.");
                    continue;
                }
                if (root.Elements(name).Count() > 1)
                {
                    Error(result, section, $"Section <{name}> appears more than once.");
                }

                var bases = section.Elements("base").ToList();
                if (bases.Count > 1) Error(result, bases[1], $"<base /> can appear only once in <{name}>.");
                if (bases.Count == 0 && section.HasElements && !isGlobalScope)
                {
                    Warn(result, section, $"<{name}> has no <base />, so policies from the enclosing scope (global/product/API) are not applied.");
                }

                foreach (var child in section.Elements())
                {
                    ValidateElement(child, name, result, project);
                }
            }
        }

        ValidateExpressions(root, result);
        CheckAntiPatterns(root, result);

        if (project != null)
        {
            var known = PolicyResolver.BuildNamedValueLookup(project.NamedValues);
            foreach (Match m in NamedValueRef.Matches(xml))
            {
                if (!known.ContainsKey(m.Groups[1].Value))
                {
                    result.Warnings.Add(new ValidationWarning { Line = LineOf(xml, m.Index), Column = 1, Message = $"Named value '{{{{{m.Groups[1].Value}}}}}' is not defined in this project." });
                }
            }
        }

        result.IsValid = result.Errors.Count == 0;
        return result;
    }

    private void ValidateElement(XElement element, string? section, ValidationResult result, ApimProject? project)
    {
        var name = element.Name.LocalName;
        var info = PolicyCatalog.Get(name);

        if (name == "base") return;

        if (info == null)
        {
            if (PolicyCatalog.ChildElements.Contains(name))
            {
                Error(result, element, $"<{name}> is not a policy on its own — it must be nested inside its parent policy.");
            }
            else
            {
                Error(result, element, $"Unknown policy <{name}>.");
            }
            return;
        }

        if (section != null && AllowedSections.TryGetValue(name, out var allowed) && !allowed.Contains(section))
        {
            Error(result, element, $"<{name}> is not allowed in <{section}> (allowed in: {string.Join(", ", allowed)}).");
        }

        foreach (var required in info.RequiredAttributes)
        {
            if (element.Attribute(required) == null)
            {
                Error(result, element, $"<{name}> requires attribute '{required}'.");
            }
        }

        foreach (var (attr, values) in info.EnumAttributes ?? new())
        {
            var actual = element.Attribute(attr)?.Value;
            if (actual == null || ApimXml.IsExpression(actual) || actual.Contains("{{")) continue;
            if (!values.Contains(actual, StringComparer.OrdinalIgnoreCase))
            {
                Error(result, element, $"<{name} {attr}=\"{actual}\"> is invalid. Allowed: {string.Join(", ", values)}.");
            }
        }

        switch (name)
        {
            case "set-header" or "set-query-parameter":
                var action = element.Attribute("exists-action")?.Value ?? "override";
                if (!action.Equals("delete", StringComparison.OrdinalIgnoreCase) && !element.Elements("value").Any())
                {
                    Error(result, element, $"<{name}> needs at least one <value> unless exists-action=\"delete\".");
                }
                break;
            case "include-fragment" when project != null:
                var id = element.Attribute("fragment-id")?.Value;
                if (id != null && !project.PolicyFragments.Any(f => string.Equals(f.Name, id, StringComparison.OrdinalIgnoreCase)))
                {
                    Error(result, element, $"Policy fragment '{id}' does not exist in this project — APIM rejects the save.");
                }
                break;
            case "set-backend-service" when project != null:
                var backend = element.Attribute("backend-id")?.Value;
                if (backend != null && !ApimXml.IsExpression(backend) && !project.Backends.Any(b => string.Equals(b.Name, backend, StringComparison.OrdinalIgnoreCase)))
                {
                    Error(result, element, $"Backend '{backend}' does not exist in this project.");
                }
                break;
            case "set-backend-service":
                if (element.Attribute("backend-id") == null && element.Attribute("base-url") == null)
                {
                    Error(result, element, "<set-backend-service> needs base-url or backend-id.");
                }
                break;
            case "choose":
                if (!element.Elements("when").Any()) Error(result, element, "<choose> needs at least one <when>.");
                foreach (var child in element.Elements())
                {
                    if (child.Name.LocalName is not ("when" or "otherwise")) Error(result, child, $"<choose> may only contain <when> and <otherwise>, not <{child.Name.LocalName}>.");
                }
                if (element.Elements("otherwise").Count() > 1) Error(result, element, "<choose> can have only one <otherwise>.");
                break;
            case "validate-jwt":
                if (element.Attribute("header-name") == null && element.Attribute("query-parameter-name") == null && element.Attribute("token-value") == null)
                {
                    Error(result, element, "<validate-jwt> needs header-name, query-parameter-name or token-value.");
                }
                if (!element.Elements("openid-config").Any() && element.Element("issuer-signing-keys") == null)
                {
                    Warn(result, element, "<validate-jwt> has no openid-config or issuer-signing-keys, so signatures cannot be verified.");
                }
                break;
            case "send-request":
                if (element.Element("set-url") == null && !string.Equals(element.Attribute("mode")?.Value, "copy", StringComparison.OrdinalIgnoreCase))
                {
                    Error(result, element, "<send-request mode=\"new\"> needs <set-url>.");
                }
                if (element.Attribute("timeout") == null) Warn(result, element, "<send-request> has no timeout (APIM default is 60s).");
                break;
            case "cache-store-value" or "cache-lookup-value" or "rate-limit-by-key" or "quota-by-key":
                break;
        }

        if (info.Level == SupportLevel.Unsupported)
        {
            Warn(result, element, $"<{name}> is valid APIM, but the local gateway can't run it ({info.Note}). Test it in UAT.");
        }

        // Recurse into nested policies (choose branches, retry/wait/limit-concurrency bodies, return-response)
        var nestedContainers = name is "when" or "otherwise" or "retry" or "wait" or "limit-concurrency" or "choose";
        foreach (var child in element.Elements())
        {
            var childName = child.Name.LocalName;
            if (name == "choose")
            {
                foreach (var branchChild in child.Elements()) ValidateElement(branchChild, section, result, project);
            }
            else if (nestedContainers)
            {
                ValidateElement(child, section, result, project);
            }
            else if (name is "return-response" or "send-request" or "send-one-way-request" && PolicyCatalog.Get(childName) is { } nested && nested.Level != SupportLevel.Structural)
            {
                foreach (var req in nested.RequiredAttributes)
                {
                    if (child.Attribute(req) == null) Error(result, child, $"<{childName}> requires attribute '{req}'.");
                }
            }
        }
    }

    private void ValidateExpressions(XElement root, ValidationResult result)
    {
        foreach (var element in root.DescendantsAndSelf())
        {
            foreach (var attribute in element.Attributes())
            {
                CheckExpression(attribute.Value, $"attribute '{attribute.Name.LocalName}' of <{element.Name.LocalName}>", element, result);
            }

            if (!element.HasElements)
            {
                var text = element.Value;
                if (element.Name.LocalName == "set-body" && string.Equals(element.Attribute("template")?.Value, "liquid", StringComparison.OrdinalIgnoreCase))
                {
                    continue; // liquid, not C#
                }
                CheckExpression(text, $"<{element.Name.LocalName}>", element, result);
            }
        }
    }

    private void CheckExpression(string value, string location, XElement element, ValidationResult result)
    {
        var trimmed = value.Trim();
        if (!trimmed.StartsWith("@(") && !trimmed.StartsWith("@{")) return;

        if (ExpressionEngine.IsUnterminated(trimmed))
        {
            Error(result, element, $"Unterminated expression in {location}: it starts with '{trimmed[..2]}' but never closes.");
            return;
        }

        ExpressionEngine.TryExtract(trimmed, out var body, out var isBlock);
        var compiled = _expressions.Compile(body, isBlock);
        var line = ((IXmlLineInfo)element).HasLineInfo() ? ((IXmlLineInfo)element).LineNumber : 0;
        foreach (var d in compiled.Diagnostics)
        {
            var msg = $"C# expression {d.Severity} in {location}: {d.Message}";
            if (d.Severity == "error") result.Errors.Add(new ValidationError { Line = line + d.Line - 1, Column = d.Column, Message = msg });
            else result.Warnings.Add(new ValidationWarning { Line = line + d.Line - 1, Column = d.Column, Message = msg });
        }
    }

    private static void CheckAntiPatterns(XElement root, ValidationResult result)
    {
        var rateLimits = root.Descendants().Count(e => e.Name.LocalName is "rate-limit" or "rate-limit-by-key");
        if (rateLimits > 3) result.Warnings.Add(new ValidationWarning { Line = 0, Column = 0, Message = "More than 3 rate-limit policies — consider consolidating." });

        var backend = root.Element("backend");
        if (backend != null && backend.Descendants("forward-request").Count() > 1)
        {
            Warn(result, backend, "More than one forward-request in <backend> — only use this inside retry/choose deliberately.");
        }
    }

    public Task<ValidationResult> ValidateExpressionAsync(string expression)
    {
        var result = new ValidationResult();
        var trimmed = expression.Trim();
        string body;
        bool isBlock;
        if (!ExpressionEngine.TryExtract(trimmed, out body, out isBlock))
        {
            body = trimmed.StartsWith('@') ? trimmed[1..] : trimmed;
            isBlock = false;
        }
        var compiled = _expressions.Compile(body, isBlock);
        foreach (var d in compiled.Diagnostics)
        {
            if (d.Severity == "error") result.Errors.Add(new ValidationError { Line = d.Line, Column = d.Column, Message = d.Message });
            else result.Warnings.Add(new ValidationWarning { Line = d.Line, Column = d.Column, Message = d.Message });
        }
        result.IsValid = result.Errors.Count == 0;
        return Task.FromResult(result);
    }

    private static void Error(ValidationResult r, XElement e, string message)
    {
        var li = (IXmlLineInfo)e;
        r.Errors.Add(new ValidationError { Line = li.HasLineInfo() ? li.LineNumber : 0, Column = li.HasLineInfo() ? li.LinePosition : 0, Message = message });
    }

    private static void Warn(ValidationResult r, XElement e, string message)
    {
        var li = (IXmlLineInfo)e;
        r.Warnings.Add(new ValidationWarning { Line = li.HasLineInfo() ? li.LineNumber : 0, Column = li.HasLineInfo() ? li.LinePosition : 0, Message = message });
    }

    private static int LineOf(string s, int index) => s.Take(index).Count(c => c == '\n') + 1;
}

using System.Text;
using ApimPolicyStudio.Core.Gateway;
using ApimPolicyStudio.Core.Gateway.Runtime;
using ApimPolicyStudio.Core.Models;
using ApimPolicyStudio.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;

namespace ApimPolicyStudio.Api.Controllers;

public record LoadFolderRequest(string Path, string? ConfigurationYamlPath);
public record ApplyEnvironmentRequest(string? ConfigurationYamlPath, string? Yaml);
public record OverridesRequest(Dictionary<string, string>? NamedValues, Dictionary<string, string>? Backends, Dictionary<string, string>? ServiceUrls);
public record SettingsRequest(bool? EnforceSubscriptionKeys, bool? AllowManagedIdentity);
public record ExpressionRunRequest(string Expression, SampleRequest? Request, Dictionary<string, string>? Variables, int? ResponseStatus, string? ResponseBody);
public record SampleRequest(string? Method, string? Url, Dictionary<string, string>? Headers, string? Body, Dictionary<string, string>? MatchedParameters);
public record ExportDiffRequest(string TargetFolder, bool IncludeContent = false, bool DetectDeletes = false);
public record ExportWriteRequest(string TargetFolder, List<string>? Paths, bool ApplyDeletes = false);
public record DriftRequest(string SubscriptionId, string ResourceGroup, string ServiceName, string? ConfigurationYamlPath);

/// <summary>Workspace + tooling around the local gateway. The gateway itself is mapped at /gateway/*.</summary>
[ApiController]
[Route("api/gateway")]
public class GatewayController : ControllerBase
{
    private readonly GatewayWorkspaceStore _store;
    private readonly LocalGatewayService _gateway;
    private readonly ApimProjectImportService _importer;
    private readonly ExpressionEngine _expressions;
    private readonly PolicyValidationService _validator;
    private readonly ProjectAnalysisService _analysis;
    private readonly RepoExportService _export;
    private readonly AzureApimImportService _azure;

    public GatewayController(GatewayWorkspaceStore store, LocalGatewayService gateway, ApimProjectImportService importer,
        ExpressionEngine expressions, PolicyValidationService validator, ProjectAnalysisService analysis,
        RepoExportService export, AzureApimImportService azure)
    {
        _store = store;
        _gateway = gateway;
        _importer = importer;
        _expressions = expressions;
        _validator = validator;
        _analysis = analysis;
        _export = export;
        _azure = azure;
    }

    // ───────────────────────── workspace ─────────────────────────

    [HttpGet("workspace")]
    public ActionResult GetWorkspace()
    {
        var ws = _store.Current;
        var p = ws.Project;
        var nv = _gateway.NamedValueLookup();
        var backends = _gateway.BackendUrls();
        return Ok(new
        {
            loaded = p.Apis.Count > 0 || p.PolicyFragments.Count > 0,
            name = p.Name,
            source = ws.SourceDescription,
            loadedAt = ws.LoadedAt,
            environment = ws.AppliedEnvironment,
            settings = new { ws.EnforceSubscriptionKeys, ws.AllowManagedIdentity },
            gatewayBaseUrl = $"{Request.Scheme}://{Request.Host}/gateway",
            apis = p.Apis.Select(a => new
            {
                a.Name, a.DisplayName, a.Path, a.ApiVersion, a.SubscriptionRequired,
                versioning = OperationRouter.FindVersionSet(p, a)?.VersioningScheme,
                gatewayPath = "/" + a.Path.Trim('/') + (OperationRouter.FindVersionSet(p, a)?.VersioningScheme == "Segment" && !string.IsNullOrEmpty(a.ApiVersion) ? "/" + a.ApiVersion : ""),
                serviceUrl = ws.ServiceUrlOverrides.TryGetValue(a.Name, out var su) ? su : a.ServiceUrl,
                serviceUrlOverridden = ws.ServiceUrlOverrides.ContainsKey(a.Name),
                hasPolicy = !string.IsNullOrWhiteSpace(a.Policy),
                operations = a.Operations.Select(o => new { o.Name, o.DisplayName, o.Method, o.UrlTemplate, hasPolicy = !string.IsNullOrWhiteSpace(o.Policy) })
            }),
            products = p.Products.Select(x => new { x.Name, x.DisplayName, x.Apis, hasPolicy = !string.IsNullOrWhiteSpace(x.Policy) }),
            fragments = p.PolicyFragments.Select(f => new { f.Name, f.Description }),
            namedValues = p.NamedValues.Select(n => new
            {
                n.Name, n.DisplayName, n.Secret,
                // Never send secret values to the browser; just whether one is set locally
                value = n.Secret ? null : (ws.NamedValueOverrides.TryGetValue(n.DisplayName, out var ov) || ws.NamedValueOverrides.TryGetValue(n.Name, out ov) ? ov : n.Value),
                hasValue = nv.TryGetValue(n.DisplayName, out var v) && v != null,
                overridden = ws.NamedValueOverrides.ContainsKey(n.DisplayName) || ws.NamedValueOverrides.ContainsKey(n.Name),
                keyVault = n.KeyVaultSecretIdentifier != null
            }),
            backends = p.Backends.Select(b => new
            {
                b.Name, b.Title, url = backends.TryGetValue(b.Name, out var u) ? u : null,
                repoUrl = b.Url, overridden = ws.BackendOverrides.ContainsKey(b.Name)
            }),
            subscriptions = ws.Subscriptions.Select(s => new { s.Name, s.Product, key = PolicyExecutor.Mask(s.Key) })
        });
    }

    /// <summary>Loads an APIOps folder (e.g. a local checkout of contoso-apim/Global) into the gateway.</summary>
    [HttpPost("workspace/load-folder")]
    public async Task<ActionResult> LoadFolder([FromBody] LoadFolderRequest request)
    {
        var root = System.IO.Path.GetFullPath(request.Path.Trim());
        if (!Directory.Exists(root)) return BadRequest(new { error = $"Folder not found: {root}" });

        var files = new Dictionary<string, string>();
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
            if (ext is not (".json" or ".xml" or ".yaml" or ".yml")) continue;
            if (new FileInfo(f).Length > 10 * 1024 * 1024) continue;
            files[System.IO.Path.GetRelativePath(root, f)] = await System.IO.File.ReadAllTextAsync(f);
        }
        var project = _importer.ParseProject(files, new DirectoryInfo(root).Name);
        if (project.Apis.Count == 0 && project.PolicyFragments.Count == 0)
        {
            return BadRequest(new { error = "No APIOps artifacts found (expected apis/, policy fragments/, named values/ ...)." });
        }

        _store.Update(ws =>
        {
            ws.Project = project;
            ws.SourceDescription = root;
            ws.LoadedAt = DateTime.UtcNow;
            ws.AppliedEnvironment = null;
        });
        _gateway.State.Reset();

        if (!string.IsNullOrWhiteSpace(request.ConfigurationYamlPath))
        {
            var applied = ApplyEnvironment(new ApplyEnvironmentRequest(request.ConfigurationYamlPath, null));
            if (applied is BadRequestObjectResult bad) return bad;
        }
        return GetWorkspace();
    }

    /// <summary>Loads the project currently open in the Project Builder into the gateway.</summary>
    [HttpPost("workspace/load-project")]
    public ActionResult LoadProject([FromBody] ApimProject project)
    {
        _store.Update(ws =>
        {
            ws.Project = project;
            ws.SourceDescription = "Project Builder";
            ws.LoadedAt = DateTime.UtcNow;
        });
        _gateway.State.Reset();
        return GetWorkspace();
    }

    [HttpGet("workspace/project")]
    public ActionResult<ApimProject> GetProject() => Ok(_store.Current.Project);

    /// <summary>
    /// Applies Pipeline/Global/configuration.&lt;env&gt;.yaml: the named values and backend URLs the
    /// publisher would set in that environment become local overrides.
    /// </summary>
    [HttpPost("workspace/environment")]
    public ActionResult ApplyEnvironment([FromBody] ApplyEnvironmentRequest request)
    {
        string yaml;
        string label;
        if (!string.IsNullOrWhiteSpace(request.Yaml))
        {
            yaml = request.Yaml;
            label = "pasted configuration";
        }
        else if (!string.IsNullOrWhiteSpace(request.ConfigurationYamlPath))
        {
            var path = System.IO.Path.GetFullPath(request.ConfigurationYamlPath);
            if (!System.IO.File.Exists(path)) return BadRequest(new { error = $"Configuration file not found: {path}" });
            yaml = System.IO.File.ReadAllText(path);
            label = System.IO.Path.GetFileName(path);
        }
        else
        {
            return BadRequest(new { error = "Provide configurationYamlPath or yaml." });
        }

        EnvironmentConfig config;
        try
        {
            config = EnvironmentConfigReader.Parse(yaml);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = $"Could not read configuration YAML: {ex.Message}" });
        }

        _store.Update(ws =>
        {
            foreach (var (k, v) in config.NamedValues) ws.NamedValueOverrides[k] = v;
            foreach (var (k, v) in config.Backends) ws.BackendOverrides[k] = v;
            ws.AppliedEnvironment = label + (config.ApimServiceName != null ? $" ({config.ApimServiceName})" : "");
        });

        var (apis, products) = EnvironmentConfigReader.Scope(_store.Current.Project, config);
        return Ok(new
        {
            applied = label,
            config.ApimServiceName,
            namedValues = config.NamedValues.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            backends = config.Backends.Count,
            publishedApis = apis,
            publishedProducts = products
        });
    }

    [HttpPut("workspace/overrides")]
    public ActionResult SetOverrides([FromBody] OverridesRequest request)
    {
        _store.Update(ws =>
        {
            Apply(ws.NamedValueOverrides, request.NamedValues);
            Apply(ws.BackendOverrides, request.Backends);
            Apply(ws.ServiceUrlOverrides, request.ServiceUrls);
        });
        return GetWorkspace();

        static void Apply(Dictionary<string, string> target, Dictionary<string, string>? changes)
        {
            foreach (var (k, v) in changes ?? new())
            {
                if (string.IsNullOrEmpty(v)) target.Remove(k);
                else target[k] = v;
            }
        }
    }

    [HttpPut("workspace/settings")]
    public ActionResult SetSettings([FromBody] SettingsRequest request)
    {
        _store.Update(ws =>
        {
            if (request.EnforceSubscriptionKeys.HasValue) ws.EnforceSubscriptionKeys = request.EnforceSubscriptionKeys.Value;
            if (request.AllowManagedIdentity.HasValue) ws.AllowManagedIdentity = request.AllowManagedIdentity.Value;
        });
        return GetWorkspace();
    }

    [HttpPost("workspace/subscriptions")]
    public ActionResult AddSubscription([FromBody] LocalSubscription sub)
    {
        if (string.IsNullOrWhiteSpace(sub.Name)) return BadRequest(new { error = "Name is required." });
        if (string.IsNullOrWhiteSpace(sub.Key)) sub.Key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _store.Update(ws =>
        {
            ws.Subscriptions.RemoveAll(s => string.Equals(s.Name, sub.Name, StringComparison.OrdinalIgnoreCase));
            ws.Subscriptions.Add(sub);
        });
        // The full key is returned once, at creation, so the user can copy it into a request
        return Ok(new { sub.Name, sub.Product, sub.Key });
    }

    [HttpDelete("workspace/subscriptions/{name}")]
    public ActionResult DeleteSubscription(string name)
    {
        _store.Update(ws => ws.Subscriptions.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)));
        return NoContent();
    }

    [HttpPost("state/reset")]
    public ActionResult ResetState()
    {
        _gateway.State.Reset();
        return Ok(new { reset = true });
    }

    // ───────────────────────── traces ─────────────────────────

    [HttpGet("traces")]
    public ActionResult Traces() => Ok(_gateway.RecentTraces.Select(t => new
    {
        t.Id, t.StartedAt, t.TotalMs, t.Api, t.Operation, method = t.IncomingRequest.Method, url = t.IncomingRequest.Url,
        status = t.FinalResponse.StatusCode, errors = t.Entries.Count(e => e.Status == "error"), warnings = t.Warnings.Count
    }));

    [HttpGet("traces/{id}")]
    public ActionResult Trace(string id) => _gateway.GetTrace(id) is { } t ? Ok(t) : NotFound();

    // ───────────────────────── effective policy ─────────────────────────

    [HttpGet("effective-policy")]
    public ActionResult EffectivePolicy([FromQuery] string api, [FromQuery] string? operation, [FromQuery] string? product)
    {
        try
        {
            var eff = _gateway.ResolveFor(api, operation, product);
            return Ok(new
            {
                xml = eff.ToXml(),
                annotated = eff.ToAnnotatedXml(),
                eff.ScopeChain,
                eff.UsedFragments,
                eff.MissingFragments,
                eff.UsedNamedValues,
                eff.MissingNamedValues,
                eff.Errors,
                steps = Steps(eff)
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    private static IEnumerable<object> Steps(EffectivePolicy eff)
    {
        foreach (var section in eff.Root.Elements())
        {
            foreach (var el in Flatten(section, 0))
            {
                var origin = el.Element.Annotation<PolicyOrigin>();
                var info = PolicyCatalog.Get(el.Element.Name.LocalName == "studio-fragment" ? "include-fragment" : el.Element.Name.LocalName);
                yield return new
                {
                    section = section.Name.LocalName,
                    depth = el.Depth,
                    policy = el.Element.Name.LocalName == "studio-fragment" ? $"fragment {el.Element.Attribute("id")?.Value}" : el.Element.Name.LocalName,
                    scope = origin?.Scope,
                    fragment = origin?.Fragment,
                    support = info?.Level.ToString() ?? "Unknown",
                    note = info?.Note
                };
            }
        }
    }

    private static IEnumerable<(System.Xml.Linq.XElement Element, int Depth)> Flatten(System.Xml.Linq.XElement parent, int depth)
    {
        foreach (var child in parent.Elements())
        {
            var name = child.Name.LocalName;
            if (PolicyCatalog.ChildElements.Contains(name) && name != "studio-fragment") continue;
            yield return (child, depth);
            if (name is "studio-fragment" or "choose" or "when" or "otherwise" or "retry" or "wait" or "limit-concurrency")
            {
                foreach (var x in Flatten(child, depth + 1)) yield return x;
            }
        }
    }

    // ───────────────────────── expression runner ─────────────────────────

    /// <summary>Evaluates one policy expression against a sample request — no downstream call is made.</summary>
    [HttpPost("expression/run")]
    public ActionResult RunExpression([FromBody] ExpressionRunRequest request)
    {
        var text = request.Expression.Trim();
        if (!ExpressionEngine.TryExtract(text, out var body, out var isBlock))
        {
            body = text;
            isBlock = text.Contains("return ", StringComparison.Ordinal) && text.TrimEnd().EndsWith(';');
        }

        var compiled = _expressions.Compile(body, isBlock);
        if (!compiled.Success)
        {
            return Ok(new { success = false, diagnostics = compiled.Diagnostics });
        }

        var traceMessages = new List<string>();
        var ctx = new GatewayContext(m => traceMessages.Add(m));
        var sample = request.Request ?? new SampleRequest("GET", "https://localhost/api/resource", null, null, null);
        var url = Uri.TryCreate(sample.Url ?? "https://localhost/", UriKind.Absolute, out var u) ? u : new Uri("https://localhost/");
        ctx.MutableRequest.Method = (sample.Method ?? "GET").ToUpperInvariant();
        ctx.MutableRequest.OriginalMutableUrl = MutableUrl.From(url);
        ctx.MutableRequest.MutableUrl = MutableUrl.From(url);
        foreach (var (k, v) in sample.Headers ?? new()) ctx.MutableRequest.MutableHeaders[k] = new[] { v };
        foreach (var (k, v) in sample.MatchedParameters ?? new()) ctx.MutableRequest.MutableMatchedParameters[k] = v;
        ctx.MutableRequest.MutableBody = new MessageBody(Encoding.UTF8.GetBytes(sample.Body ?? string.Empty));
        foreach (var (k, v) in request.Variables ?? new()) ctx.MutableVariables[k] = ParseVariable(v);
        if (request.ResponseStatus.HasValue || request.ResponseBody != null)
        {
            ctx.MutableResponse = new GatewayResponse { StatusCode = request.ResponseStatus ?? 200, MutableBody = new MessageBody(Encoding.UTF8.GetBytes(request.ResponseBody ?? string.Empty)) };
        }
        ctx.Api = new SimpleApi("sample-api", "Sample API", "sample", new[] { "https" }, new Uri("https://backend.local"), new SimpleKeyNames("Ocp-Apim-Subscription-Key", "subscription-key"), "1.0", "1", true);
        ctx.Operation = new SimpleOperation("sample-operation", ctx.MutableRequest.Method, "Sample operation", url.AbsolutePath);
        ctx.Subscription = new SimpleSubscription(DateTime.UtcNow, null, "sample-subscription", "sample-key", "Sample subscription", "sample-key", "sample-key-2", DateTime.UtcNow);

        try
        {
            var value = compiled.Evaluate!(ctx);
            return Ok(new
            {
                success = true,
                type = value?.GetType().Name ?? "null",
                value = VariableTypes.Describe(value),
                allowedAsVariable = VariableTypes.IsAllowed(value),
                trace = traceMessages,
                diagnostics = compiled.Diagnostics
            });
        }
        catch (Exception ex)
        {
            var inner = ex is System.Reflection.TargetInvocationException t ? t.InnerException ?? ex : ex;
            return Ok(new { success = false, runtimeError = $"{inner.GetType().Name}: {inner.Message}", diagnostics = compiled.Diagnostics });
        }
    }

    private static object ParseVariable(string raw)
    {
        var t = raw.Trim();
        if (bool.TryParse(t, out var b)) return b;
        if (int.TryParse(t, out var i)) return i;
        if (t.StartsWith('{')) try { return JObject.Parse(t); } catch { }
        if (t.StartsWith('[')) try { return JArray.Parse(t); } catch { }
        return raw;
    }

    // ───────────────────────── validation with project context ─────────────────────────

    [HttpPost("validate")]
    public ActionResult<ValidationResult> ValidateInProject([FromBody] ValidatePolicyRequest request)
        => Ok(_validator.Validate(request.Xml, _store.Current.Project));

    /// <summary>Validates every policy document in the loaded project — the pre-PR check.</summary>
    [HttpGet("validate-all")]
    public ActionResult ValidateAll()
    {
        var project = _store.Current.Project;
        var results = ProjectAnalysisService.PolicyDocuments(project).Select(d =>
        {
            var r = _validator.Validate(d.Xml, project, isGlobalScope: d.Where == "global");
            return new { where = d.Where, r.IsValid, errors = r.Errors, warnings = r.Warnings };
        }).ToList();
        return Ok(new
        {
            documents = results.Count,
            invalid = results.Count(r => !r.IsValid),
            errors = results.Sum(r => r.errors.Count),
            warnings = results.Sum(r => r.warnings.Count),
            results
        });
    }

    // ───────────────────────── analysis ─────────────────────────

    [HttpGet("coverage")]
    public ActionResult Coverage()
    {
        var rows = _analysis.Coverage(_store.Current.Project);
        return Ok(new
        {
            policies = rows,
            totalUses = rows.Sum(r => r.Uses),
            runnableUses = rows.Where(r => r.Support is "Native" or "LocalState" or "Emulated" or "TraceOnly").Sum(r => r.Uses),
            unsupported = rows.Where(r => r.Support is "Unsupported" or "Unknown").Select(r => r.Policy)
        });
    }

    [HttpGet("fragments/usage")]
    public ActionResult FragmentUsage() => Ok(_analysis.FragmentUsages(_store.Current.Project));

    /// <summary>Compares the loaded project with a live APIM instance. Read-only: only GETs are made.</summary>
    [HttpPost("drift")]
    public async Task<ActionResult> Drift([FromBody] DriftRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.SubscriptionId) || string.IsNullOrWhiteSpace(request.ResourceGroup) || string.IsNullOrWhiteSpace(request.ServiceName))
        {
            return BadRequest(new { error = "subscriptionId, resourceGroup and serviceName are required." });
        }
        List<string>? scope = null;
        if (!string.IsNullOrWhiteSpace(request.ConfigurationYamlPath) && System.IO.File.Exists(request.ConfigurationYamlPath))
        {
            var cfg = EnvironmentConfigReader.Parse(await System.IO.File.ReadAllTextAsync(request.ConfigurationYamlPath));
            if (cfg.ProductApis.Count > 0) scope = EnvironmentConfigReader.Scope(_store.Current.Project, cfg).PublishedApis;
        }
        try
        {
            var live = await _azure.ImportAsync(request.SubscriptionId, request.ResourceGroup, request.ServiceName, scope, ct);
            var local = _store.Current.Project;
            if (scope != null)
            {
                local = new ApimProject
                {
                    Name = local.Name, GlobalPolicy = local.GlobalPolicy, Apis = local.Apis.Where(a => scope.Contains(a.Name, StringComparer.OrdinalIgnoreCase)).ToList(),
                    Products = local.Products, PolicyFragments = local.PolicyFragments, NamedValues = local.NamedValues, Backends = local.Backends, VersionSets = local.VersionSets
                };
            }
            return Ok(_analysis.Compare(local, live, request.ServiceName, scope));
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex is Azure.RequestFailedException rf ? $"Azure request failed ({rf.Status}): {rf.ErrorCode}" : ex.Message });
        }
    }

    // ───────────────────────── repo export ─────────────────────────

    [HttpPost("export/diff")]
    public async Task<ActionResult<ExportDiff>> ExportDiff([FromBody] ExportDiffRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TargetFolder)) return BadRequest(new { error = "targetFolder is required." });
        return Ok(await _export.DiffAsync(_store.Current.Project, request.TargetFolder, request.IncludeContent, request.DetectDeletes));
    }

    /// <summary>Writes the definitions into the repo folder. Does not commit — the developer reviews and pushes.</summary>
    [HttpPost("export/write")]
    public async Task<ActionResult<ExportDiff>> ExportWrite([FromBody] ExportWriteRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TargetFolder)) return BadRequest(new { error = "targetFolder is required." });
        var full = System.IO.Path.GetFullPath(request.TargetFolder);
        // Refuse to write into a folder that isn't inside a git checkout — this is meant for a repo
        if (!IsInsideGitRepo(full)) return BadRequest(new { error = $"{full} is not inside a git repository. Point at your contoso-apim checkout (e.g. …\\contoso-apim\\Global)." });
        return Ok(await _export.WriteAsync(_store.Current.Project, full, request.Paths, request.ApplyDeletes));
    }

    private static bool IsInsideGitRepo(string path)
    {
        var dir = new DirectoryInfo(path);
        while (dir != null)
        {
            if (Directory.Exists(System.IO.Path.Combine(dir.FullName, ".git")) || System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, ".git"))) return true;
            dir = dir.Parent;
        }
        return false;
    }
}

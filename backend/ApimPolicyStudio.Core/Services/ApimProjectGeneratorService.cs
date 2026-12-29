using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Services;

/// <summary>
/// Writes a project in the exact layout the Azure APIOps extractor produces and the publisher
/// consumes (the layout of contoso-apim/Global): resource folders named by resource name,
/// <c>{"properties": {...}}</c> information files with sorted keys, operations as policy-only
/// folders (operations come from the specification), and secrets written without a value.
/// When a resource was imported, its original information JSON is preserved and only the fields
/// the studio edits are overwritten — so an unchanged import exports byte-identical files.
/// </summary>
public class ApimProjectGeneratorService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public Task<Dictionary<string, string>> GenerateProjectStructureAsync(ApimProject project)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var api in project.Apis)
        {
            var folder = $"apis/{FolderName(api.Name)}";
            var props = new Dictionary<string, object?>
            {
                ["apiRevision"] = api.ApiRevision,
                ["apiVersion"] = api.ApiVersion,
                ["apiVersionSetId"] = api.ApiVersionSetId,
                ["description"] = api.Description,
                ["displayName"] = api.DisplayName,
                ["isCurrent"] = api.IsCurrent,
                ["path"] = api.Path,
                ["protocols"] = api.Protocols,
                ["serviceUrl"] = api.ServiceUrl,
                ["subscriptionKeyParameterNames"] = new Dictionary<string, object?>
                {
                    ["header"] = api.SubscriptionKeyParameterName ?? "Ocp-Apim-Subscription-Key",
                    ["query"] = api.SubscriptionKeyQueryParameterName ?? "subscription-key"
                },
                ["subscriptionRequired"] = api.SubscriptionRequired
            };
            files[$"{folder}/apiInformation.json"] = Information(api.InformationJson, props,
                defaults: new() { ["authenticationSettings"] = new JsonObject() });

            if (!string.IsNullOrWhiteSpace(api.Policy)) files[$"{folder}/policy.xml"] = api.Policy;

            if (!string.IsNullOrWhiteSpace(api.SpecificationContent))
            {
                var isYaml = api.SpecificationFormat?.Contains("yaml", StringComparison.OrdinalIgnoreCase) == true;
                files[$"{folder}/specification.{(isYaml ? "yaml" : "json")}"] = api.SpecificationContent;
            }

            foreach (var op in api.Operations.Where(o => !string.IsNullOrWhiteSpace(o.Policy)))
            {
                files[$"{folder}/operations/{FolderName(op.Name)}/policy.xml"] = op.Policy!;
            }
        }

        foreach (var backend in project.Backends)
        {
            var props = new Dictionary<string, object?>
            {
                ["protocol"] = backend.Protocol,
                ["url"] = backend.Url
            };
            if (!string.IsNullOrEmpty(backend.Title) && backend.Title != backend.Name) props["title"] = backend.Title;
            files[$"backends/{FolderName(backend.Name)}/backendInformation.json"] = Information(backend.InformationJson, props,
                defaults: new()
                {
                    ["credentials"] = new JsonObject { ["header"] = new JsonObject(), ["query"] = new JsonObject() },
                    ["tls"] = new JsonObject { ["validateCertificateChain"] = true, ["validateCertificateName"] = true }
                });
        }

        foreach (var nv in project.NamedValues)
        {
            var props = new Dictionary<string, object?>
            {
                ["displayName"] = nv.DisplayName,
                ["secret"] = nv.Secret,
                ["tags"] = nv.Tags
            };
            // Secrets never go to the repo: the publisher takes them from configuration.<env>.yaml / Key Vault
            if (!nv.Secret) props["value"] = nv.Value;
            if (!string.IsNullOrEmpty(nv.KeyVaultSecretIdentifier))
            {
                props["keyVault"] = new Dictionary<string, object?> { ["secretIdentifier"] = nv.KeyVaultSecretIdentifier };
            }
            var json = Information(nv.InformationJson, props);
            if (nv.Secret) json = RemoveProperty(json, "value");
            files[$"named values/{FolderName(nv.Name)}/namedValueInformation.json"] = json;
        }

        foreach (var fragment in project.PolicyFragments)
        {
            var folder = $"policy fragments/{FolderName(fragment.Name)}";
            files[$"{folder}/policyFragmentInformation.json"] = Information(fragment.InformationJson,
                new Dictionary<string, object?> { ["description"] = fragment.Description });
            files[$"{folder}/policy.xml"] = fragment.PolicyContent;
        }

        foreach (var product in project.Products)
        {
            var folder = $"products/{FolderName(product.Name)}";
            var props = new Dictionary<string, object?>
            {
                ["approvalRequired"] = product.ApprovalRequired,
                ["description"] = product.Description,
                ["displayName"] = product.DisplayName,
                ["state"] = product.Published ? "published" : "notPublished",
                ["subscriptionRequired"] = product.SubscriptionRequired
            };
            if (product.SubscriptionsLimit.HasValue) props["subscriptionsLimit"] = product.SubscriptionsLimit;
            files[$"{folder}/productInformation.json"] = Information(product.InformationJson, props);

            if (product.Apis.Count > 0) files[$"{folder}/apis.json"] = NameList(product.Apis);
            if (product.Groups.Count > 0) files[$"{folder}/groups.json"] = NameList(product.Groups);
            if (!string.IsNullOrWhiteSpace(product.Policy)) files[$"{folder}/policy.xml"] = product.Policy;
        }

        foreach (var tag in project.Tags)
        {
            files[$"tags/{FolderName(tag)}/tagInformation.json"] = Information(null,
                new Dictionary<string, object?> { ["displayName"] = tag });
        }

        foreach (var vs in project.VersionSets)
        {
            var props = new Dictionary<string, object?>
            {
                ["displayName"] = vs.DisplayName,
                ["versioningScheme"] = vs.VersioningScheme
            };
            if (!string.IsNullOrEmpty(vs.Description)) props["description"] = vs.Description;
            if (!string.IsNullOrEmpty(vs.VersionHeaderName)) props["versionHeaderName"] = vs.VersionHeaderName;
            if (!string.IsNullOrEmpty(vs.VersionQueryName)) props["versionQueryName"] = vs.VersionQueryName;
            files[$"version sets/{FolderName(vs.Name)}/apiVersionSetInformation.json"] = Information(vs.InformationJson, props);
        }

        foreach (var schema in project.Schemas)
        {
            var folder = $"schemas/{FolderName(schema.Name)}";
            files[$"{folder}/schemaInformation.json"] = Information(null,
                new Dictionary<string, object?> { ["contentType"] = schema.ContentType });
            var ext = schema.ContentType.Contains("json") ? "json" : "xml";
            files[$"{folder}/schema.{ext}"] = schema.Content;
        }

        files["policy.xml"] = string.IsNullOrWhiteSpace(project.GlobalPolicy) ? DefaultGlobalPolicy : project.GlobalPolicy;

        return Task.FromResult(files);
    }

    /// <summary>
    /// Merges edited properties into the original information JSON (or a fresh one), drops nulls,
    /// and writes properties sorted by key with 2-space indentation and LF line endings, like the extractor.
    /// </summary>
    private static string Information(string? original, Dictionary<string, object?> edited, Dictionary<string, JsonNode?>? defaults = null)
    {
        var hasOriginal = false;
        JsonObject props;
        if (!string.IsNullOrWhiteSpace(original) && JsonNode.Parse(original.TrimStart('\uFEFF')) is JsonObject root &&
            root["properties"] is JsonObject existing)
        {
            props = (JsonObject)existing.DeepClone();
            hasOriginal = true;
        }
        else
        {
            props = new JsonObject();
            foreach (var (k, v) in defaults ?? new()) props[k] = v?.DeepClone();
        }

        foreach (var (key, value) in edited)
        {
            if (value == null)
            {
                props.Remove(key);
                continue;
            }
            // Don't introduce keys the extractor omitted when the value is just the default —
            // otherwise an unchanged import shows up as a diff in the PR.
            if (hasOriginal && !props.ContainsKey(key) && IsDefault(value)) continue;
            props[key] = JsonSerializer.SerializeToNode(value, JsonOptions);
        }

        var sorted = new JsonObject();
        foreach (var kv in props.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sorted[kv.Key] = SortNode(kv.Value);
        }
        var doc = new JsonObject { ["properties"] = sorted };
        return doc.ToJsonString(JsonOptions).Replace("\r\n", "\n");
    }

    private static bool IsDefault(object value) => value switch
    {
        bool b => !b,
        string s => s.Length == 0,
        System.Collections.ICollection c => c.Count == 0,
        _ => false
    };

    private static JsonNode? SortNode(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, SortNode(p.Value)))),
        JsonArray a => new JsonArray(a.Select(x => SortNode(x)).ToArray()),
        _ => node?.DeepClone()
    };

    private static string RemoveProperty(string json, string property)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        (root["properties"] as JsonObject)?.Remove(property);
        return root.ToJsonString(JsonOptions).Replace("\r\n", "\n");
    }

    private static string NameList(IEnumerable<string> names)
        => new JsonArray(names.Select(n => (JsonNode)new JsonObject { ["name"] = n }).ToArray()).ToJsonString(JsonOptions).Replace("\r\n", "\n");

    /// <summary>APIOps folder names are the resource name verbatim (case and dashes preserved).</summary>
    private static string FolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray());
    }

    private const string DefaultGlobalPolicy = @"<policies>
	<inbound />
	<backend>
		<forward-request />
	</backend>
	<outbound />
	<on-error />
</policies>";

    public async Task<byte[]> GenerateZipArchiveAsync(ApimProject project, string? rootFolder = null)
    {
        var files = await GenerateProjectStructureAsync(project);
        var prefix = string.IsNullOrWhiteSpace(rootFolder) ? string.Empty : rootFolder.Trim('/') + "/";

        using var memoryStream = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(memoryStream, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var file in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var entry = archive.CreateEntry(prefix + file.Key);
                await using var entryStream = entry.Open();
                var bytes = new UTF8Encoding(false).GetBytes(file.Value);
                await entryStream.WriteAsync(bytes);
            }
        }

        return memoryStream.ToArray();
    }
}

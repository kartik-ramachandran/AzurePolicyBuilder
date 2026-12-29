using System.Text.Json;
using System.Text.Json.Serialization;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Gateway;

/// <summary>
/// The project the local gateway is serving, plus machine-local values the repo deliberately
/// doesn't hold: secret named values, backend URLs per environment, test subscription keys.
/// Overrides are written to the studio data folder — never into the exported definitions.
/// </summary>
public sealed class GatewayWorkspace
{
    public ApimProject Project { get; set; } = new();
    public string? SourceDescription { get; set; }
    public DateTime? LoadedAt { get; set; }

    /// <summary>Named value overrides keyed by display name or name (secrets, per-env values).</summary>
    public Dictionary<string, string> NamedValueOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Backend URL overrides keyed by backend id — point at localhost or a dev environment.</summary>
    public Dictionary<string, string> BackendOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>API serviceUrl overrides keyed by API name.</summary>
    public Dictionary<string, string> ServiceUrlOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Local test subscriptions: key → product.</summary>
    public List<LocalSubscription> Subscriptions { get; set; } = new();

    /// <summary>Which environment configuration YAML (if any) was applied.</summary>
    public string? AppliedEnvironment { get; set; }

    public bool EnforceSubscriptionKeys { get; set; } = true;
    public bool AllowManagedIdentity { get; set; } = true;
}

public sealed class LocalSubscription
{
    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string? Product { get; set; }
}

public sealed class GatewayWorkspaceStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private GatewayWorkspace _workspace;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public GatewayWorkspaceStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "gateway-workspace.json");
        _workspace = Load();
    }

    public GatewayWorkspace Current
    {
        get { lock (_lock) return _workspace; }
    }

    /// <summary>The persisted workspace JSON (used to seed the local container).</summary>
    public string ExportJson()
    {
        lock (_lock) return JsonSerializer.Serialize(_workspace, Json);
    }

    public void Update(Action<GatewayWorkspace> change)
    {
        lock (_lock)
        {
            change(_workspace);
            File.WriteAllText(_path, JsonSerializer.Serialize(_workspace, Json));
        }
    }

    private GatewayWorkspace Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var ws = JsonSerializer.Deserialize<GatewayWorkspace>(File.ReadAllText(_path), Json);
                if (ws != null)
                {
                    // Dictionaries lose their comparer through serialization
                    ws.NamedValueOverrides = new(ws.NamedValueOverrides, StringComparer.OrdinalIgnoreCase);
                    ws.BackendOverrides = new(ws.BackendOverrides, StringComparer.OrdinalIgnoreCase);
                    ws.ServiceUrlOverrides = new(ws.ServiceUrlOverrides, StringComparer.OrdinalIgnoreCase);
                    return ws;
                }
            }
        }
        catch
        {
            // A corrupt workspace file shouldn't block startup — start empty
        }
        return new GatewayWorkspace();
    }
}

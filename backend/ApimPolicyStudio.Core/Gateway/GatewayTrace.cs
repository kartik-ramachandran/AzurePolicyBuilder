namespace ApimPolicyStudio.Core.Gateway;

public sealed class TraceEntry
{
    public int Depth { get; set; }
    public string Section { get; set; } = string.Empty;
    public string Policy { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string? Fragment { get; set; }
    public int Line { get; set; }
    /// <summary>ok | skipped | error | warning | info</summary>
    public string Status { get; set; } = "ok";
    public string Message { get; set; } = string.Empty;
    public double StartMs { get; set; }
    public double DurationMs { get; set; }
    public Dictionary<string, string> Details { get; set; } = new();
    public string? Support { get; set; }
}

public sealed class HttpSnapshot
{
    public string Method { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public int? StatusCode { get; set; }
    public string? StatusReason { get; set; }
    public Dictionary<string, string> Headers { get; set; } = new();
    public string? Body { get; set; }
    public double? DurationMs { get; set; }
}

public sealed class GatewayTrace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public double TotalMs { get; set; }
    public string? Api { get; set; }
    public string? Operation { get; set; }
    public string? Product { get; set; }
    public string? Subscription { get; set; }
    public HttpSnapshot IncomingRequest { get; set; } = new();
    public List<HttpSnapshot> OutboundCalls { get; set; } = new();
    public HttpSnapshot FinalResponse { get; set; } = new();
    public List<TraceEntry> Entries { get; set; } = new();
    public Dictionary<string, string> FinalVariables { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public string? Error { get; set; }
    public string? EffectivePolicyXml { get; set; }
}

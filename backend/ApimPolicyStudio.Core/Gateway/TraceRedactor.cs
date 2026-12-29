namespace ApimPolicyStudio.Core.Gateway;

/// <summary>
/// Last line of defence: scrubs every known secret value from every string in a trace before it is
/// stored or returned, wherever a policy happened to copy it (headers, URLs, bodies, messages).
/// </summary>
public static class TraceRedactor
{
    private const string Mask = "••••";

    public static void Redact(GatewayTrace trace, IReadOnlyCollection<string> secrets)
    {
        if (secrets.Count == 0) return;
        var ordered = secrets.Where(s => s.Length >= 4).OrderByDescending(s => s.Length).ToList();
        string R(string? s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? string.Empty;
            foreach (var secret in ordered)
            {
                if (s.Contains(secret, StringComparison.Ordinal)) s = s.Replace(secret, Mask, StringComparison.Ordinal);
                var escaped = Uri.EscapeDataString(secret);
                if (escaped != secret && s.Contains(escaped, StringComparison.Ordinal)) s = s.Replace(escaped, Mask, StringComparison.Ordinal);
            }
            return s;
        }

        Snapshot(trace.IncomingRequest, R);
        Snapshot(trace.FinalResponse, R);
        foreach (var call in trace.OutboundCalls) Snapshot(call, R);
        foreach (var e in trace.Entries)
        {
            e.Message = R(e.Message);
            foreach (var k in e.Details.Keys.ToList()) e.Details[k] = R(e.Details[k]);
        }
        foreach (var k in trace.FinalVariables.Keys.ToList()) trace.FinalVariables[k] = R(trace.FinalVariables[k]);
        for (var i = 0; i < trace.Warnings.Count; i++) trace.Warnings[i] = R(trace.Warnings[i]);
        trace.Error = trace.Error == null ? null : R(trace.Error);
        trace.EffectivePolicyXml = trace.EffectivePolicyXml == null ? null : R(trace.EffectivePolicyXml);
    }

    private static void Snapshot(HttpSnapshot s, Func<string?, string> r)
    {
        s.Url = r(s.Url);
        s.Body = s.Body == null ? null : r(s.Body);
        foreach (var k in s.Headers.Keys.ToList()) s.Headers[k] = r(s.Headers[k]);
    }
}

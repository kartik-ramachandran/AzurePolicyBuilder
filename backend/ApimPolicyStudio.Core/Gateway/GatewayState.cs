using System.Collections.Concurrent;

namespace ApimPolicyStudio.Core.Gateway;

/// <summary>In-memory state for policies whose APIM state lives in the gateway (counters, cache).</summary>
public sealed class GatewayState
{
    private readonly ConcurrentDictionary<string, (object Value, DateTime Expires)> _cache = new();
    private readonly ConcurrentDictionary<string, CounterWindow> _counters = new();
    private readonly ConcurrentDictionary<string, int> _concurrency = new();

    public bool TryGetCache(string key, out object? value)
    {
        value = null;
        if (_cache.TryGetValue(key, out var entry))
        {
            if (entry.Expires > DateTime.UtcNow)
            {
                value = entry.Value;
                return true;
            }
            _cache.TryRemove(key, out _);
        }
        return false;
    }

    public void SetCache(string key, object value, TimeSpan duration) => _cache[key] = (value, DateTime.UtcNow + duration);

    public void RemoveCache(string key) => _cache.TryRemove(key, out _);

    public IReadOnlyDictionary<string, string> CacheSnapshot() => _cache
        .Where(kv => kv.Value.Expires > DateTime.UtcNow)
        .ToDictionary(kv => kv.Key, kv => $"expires {kv.Value.Expires:O}");

    /// <summary>Increments the counter for a window and returns (count, retry-after seconds).</summary>
    public (long Count, int RetryAfter) Hit(string key, int renewalSeconds, long increment = 1)
    {
        var now = DateTime.UtcNow;
        var window = _counters.AddOrUpdate(key,
            _ => new CounterWindow(now, increment),
            (_, w) => now - w.Start >= TimeSpan.FromSeconds(renewalSeconds) ? new CounterWindow(now, increment) : w with { Count = w.Count + increment });
        var retry = (int)Math.Ceiling((window.Start.AddSeconds(renewalSeconds) - now).TotalSeconds);
        return (window.Count, Math.Max(retry, 1));
    }

    public bool TryEnter(string key, int max)
    {
        var entered = false;
        _concurrency.AddOrUpdate(key, _ => { entered = max > 0; return entered ? 1 : 0; },
            (_, v) => { if (v < max) { entered = true; return v + 1; } entered = false; return v; });
        return entered;
    }

    public void Exit(string key) => _concurrency.AddOrUpdate(key, 0, (_, v) => Math.Max(0, v - 1));

    public void Reset()
    {
        _cache.Clear();
        _counters.Clear();
        _concurrency.Clear();
    }

    private sealed record CounterWindow(DateTime Start, long Count);
}

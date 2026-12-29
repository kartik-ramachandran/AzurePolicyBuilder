using System.Diagnostics;

namespace ApimPolicyStudio.Api.Services;

/// <summary>What finished in one second of the test.</summary>
public sealed record LoadSecond(int Second, int Passed, int Failed, double AverageMs);

public sealed record LoadReport(
    string Id, DateTime At, string Name, string Mode, string Method, string Url, int Users, int Seconds, int RampSeconds,
    bool Running, bool Stopped, double ElapsedSeconds, long Total, long Passed, long Failed, long Unfinished, double PerSecond,
    double MinMs, double AverageMs, double MedianMs, double P95Ms, double P99Ms, double MaxMs,
    Dictionary<int, long> Statuses, long TimedOut, long NoResponse, Dictionary<string, long> Errors, List<LoadSecond> Timeline);

/// <summary>
/// One load test's live numbers. Times go into a histogram, so a long fast test uses the same small
/// amount of memory as a short one: exact to 0.1 ms up to 1 second, 1 ms up to 10 seconds, then 10 ms.
/// </summary>
public sealed class LoadRun(string name, string mode, string method, string url, int users, int seconds, int rampSeconds, int timeoutSeconds)
{
    private readonly object _lock = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly DateTime _at = DateTime.UtcNow;
    private readonly long[] _buckets = new long[10_000 + 9_000 + 60_000];
    // A request may start in the last second and then take its whole timeout
    private readonly (int Passed, int Failed, double Ms)[] _seconds = new (int, int, double)[seconds + timeoutSeconds + 5];
    private readonly Dictionary<int, long> _statuses = new();
    private readonly Dictionary<string, long> _errors = new();
    private long _started, _passed, _failed, _timedOut, _noResponse, _timed;
    private double _sum, _min = double.MaxValue, _max;

    public string Id { get; } = Guid.NewGuid().ToString("n");
    public string Name => name;
    public int Users => users;
    public int Seconds => seconds;
    public int RampSeconds => rampSeconds;
    public bool Running { get; private set; } = true;
    public CancellationToken Stop => _stop.Token;
    public TimeSpan Elapsed => _watch.Elapsed;

    public void Cancel() => _stop.Cancel();

    public void Started() => Interlocked.Increment(ref _started);

    public void Record(int status, double ms, bool passed, string error, bool timedOut)
    {
        lock (_lock)
        {
            if (passed) _passed++; else _failed++;
            ref var second = ref _seconds[Math.Min((int)_watch.Elapsed.TotalSeconds, _seconds.Length - 1)];
            if (passed) second.Passed++; else second.Failed++;
            second.Ms += ms;
            if (status != 0) _statuses[status] = _statuses.GetValueOrDefault(status) + 1;
            else if (timedOut) _timedOut++;
            else _noResponse++;
            if (error.Length > 0 && (_errors.ContainsKey(error) || _errors.Count < 10)) _errors[error] = _errors.GetValueOrDefault(error) + 1;

            // A refused connection says nothing about how fast the API is; a timeout does
            if (status == 0 && !timedOut) return;
            _timed++;
            _sum += ms;
            _min = Math.Min(_min, ms);
            _max = Math.Max(_max, ms);
            _buckets[Math.Min(ms < 1_000 ? (int)(ms * 10) : ms < 10_000 ? 9_000 + (int)ms : 18_000 + (int)(ms / 10), _buckets.Length - 1)]++;
        }
    }

    public void Problem(string message) { lock (_lock) _errors[message] = 1; }

    public void Finish()
    {
        lock (_lock) { _watch.Stop(); Running = false; }
    }

    private double Percentile(double p)
    {
        if (_timed == 0) return 0;
        var rank = (long)Math.Ceiling(_timed * p);
        long seen = 0;
        for (var i = 0; i < _buckets.Length; i++)
        {
            if ((seen += _buckets[i]) < rank) continue;
            var ms = i < 10_000 ? i / 10.0 + 0.05 : i < 19_000 ? i - 9_000 + 0.5 : (i - 18_000) * 10.0 + 5;
            return Math.Round(Math.Clamp(ms, _min, _max), 1);
        }
        return Math.Round(_max, 1);
    }

    public LoadReport Report()
    {
        lock (_lock)
        {
            var elapsed = _watch.Elapsed.TotalSeconds;
            var total = _passed + _failed;
            var last = Math.Min((int)elapsed, _seconds.Length - 1);
            // The current second is still filling up; showing it would look like a drop
            var count = Running ? last : last + 1;
            return new LoadReport(Id, _at, name, mode, method, url, users, seconds, rampSeconds, Running, _stop.IsCancellationRequested,
                Math.Round(elapsed, 1), total, _passed, _failed, Math.Max(0, Interlocked.Read(ref _started) - total), elapsed > 0 ? Math.Round(total / elapsed, 1) : 0,
                _timed == 0 ? 0 : Math.Round(_min, 1), _timed == 0 ? 0 : Math.Round(_sum / _timed, 1), Percentile(.5), Percentile(.95), Percentile(.99), Math.Round(_max, 1),
                new(_statuses), _timedOut, _noResponse, new(_errors),
                _seconds.Take(count).Select((s, i) => new LoadSecond(i, s.Passed, s.Failed, s.Passed + s.Failed == 0 ? 0 : Math.Round(s.Ms / (s.Passed + s.Failed), 1))).ToList());
        }
    }
}

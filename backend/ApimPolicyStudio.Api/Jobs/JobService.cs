using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ApimPolicyStudio.Core.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace ApimPolicyStudio.Api.Jobs;

public sealed record Job
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public string? Page { get; init; }
    /// <summary>True for work that carries on without the page that started it.</summary>
    public bool Background { get; init; }
    public required string User { get; init; }
    /// <summary>running, done, failed, cancelled, or interrupted (the studio closed while it ran).</summary>
    public string Status { get; init; } = "running";
    public DateTime StartedAt { get; init; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; init; }
    public string? Message { get; init; }
    public string? Progress { get; init; }
    public bool CanCancel { get; init; }
    public bool HasResult { get; init; }
    /// <summary>The page that shows the outcome has shown it.</summary>
    public bool Seen { get; init; }
}

public sealed record JobResult(int Status, string? ContentType, byte[] Body);

/// <summary>
/// One log for everything people do here. Background work is tracked while it runs and its result is
/// kept (encrypted), so a page that was left can show it later. Entries can't be deleted from the app.
/// </summary>
public sealed class JobService
{
    private const int KeepEntries = 20_000;
    private const int KeepResults = 100;
    private const int MaxResultBytes = 64 * 1024 * 1024;

    private sealed class Live(Job job, Action? cancel)
    {
        public Job Job = job;
        public readonly Action? Cancel = cancel;
        public bool Cancelled;
        public bool Ending;
        public readonly TaskCompletionSource Ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly StudioDatabase _db;
    private readonly IDataProtector _protector;
    private readonly ILogger<JobService> _logger;
    private readonly ConcurrentDictionary<string, Live> _live = new();

    /// <summary>The app has no sign-in: the person is whoever runs it on this machine.</summary>
    public static readonly string User = Environment.GetEnvironmentVariable("APIM_STUDIO_CONTAINER") == "1" ? "Docker" : Environment.UserName;

    public JobService(StudioDatabase db, IDataProtectionProvider protection, ILogger<JobService> logger)
    {
        _db = db;
        _protector = protection.CreateProtector("ApimPolicyStudio.JobResult.v1");
        _logger = logger;
        Run(@"CREATE TABLE IF NOT EXISTS Jobs (
    Seq INTEGER PRIMARY KEY AUTOINCREMENT,
    Id TEXT NOT NULL UNIQUE,
    Kind TEXT NOT NULL,
    Title TEXT NOT NULL,
    Page TEXT,
    Background INTEGER NOT NULL,
    User TEXT NOT NULL,
    Status TEXT NOT NULL,
    StartedAt TEXT NOT NULL,
    FinishedAt TEXT,
    Message TEXT,
    Seen INTEGER NOT NULL DEFAULT 0,
    ResultStatus INTEGER,
    ResultType TEXT,
    Result BLOB
);
UPDATE Jobs SET Status = 'interrupted', FinishedAt = $now, Message = 'The studio was closed while this was running.' WHERE Status = 'running';", ("$now", Stamp(DateTime.UtcNow)));
    }

    // ------------------------------------------------------------------ writing

    public Job Begin(string kind, string title, string? page, bool background, Action? cancel = null)
    {
        var job = new Job { Id = Guid.NewGuid().ToString("n"), Kind = kind, Title = Short(title, 400)!, Page = page, Background = background, User = User, CanCancel = cancel != null };
        _live[job.Id] = new Live(job, cancel);
        Try(() => Run(@"INSERT INTO Jobs (Id, Kind, Title, Page, Background, User, Status, StartedAt) VALUES ($id, $kind, $title, $page, $background, $user, 'running', $at);
DELETE FROM Jobs WHERE Seq <= (SELECT MAX(Seq) FROM Jobs) - $keep;",
            ("$id", job.Id), ("$kind", kind), ("$title", job.Title), ("$page", page), ("$background", background ? 1 : 0), ("$user", User), ("$at", Stamp(job.StartedAt)), ("$keep", KeepEntries)));
        return job;
    }

    public void Progress(string id, string text)
    {
        if (_live.TryGetValue(id, out var live)) live.Job = live.Job with { Progress = text };
    }

    public void End(string id, string status, string? message, JobResult? result = null)
    {
        if (!_live.TryGetValue(id, out var live)) return;
        lock (live)
        {
            if (live.Ending) return;
            live.Ending = true; // too late to cancel from here on
        }
        // Someone asked for it to stop: however the work then ended, that is what happened
        if (live.Cancelled) (status, message, result) = ("cancelled", status == "cancelled" ? message : null, null);
        var ended = DateTime.UtcNow;
        if (result is { Body.Length: > MaxResultBytes }) result = null;
        Try(() => Run(@"UPDATE Jobs SET Status = $status, FinishedAt = $at, Message = $message, ResultStatus = $code, ResultType = $type, Result = $body WHERE Id = $id;
UPDATE Jobs SET Result = NULL WHERE Result IS NOT NULL AND Seq NOT IN (SELECT Seq FROM Jobs WHERE Result IS NOT NULL ORDER BY Seq DESC LIMIT $keep);",
            ("$status", status), ("$at", Stamp(ended)), ("$message", Short(message, 1000)), ("$code", result?.Status), ("$type", result?.ContentType),
            ("$body", result == null ? null : _protector.Protect(Zip(result.Body))), ("$id", id), ("$keep", KeepResults)));
        _live.TryRemove(id, out _);
        live.Ended.TrySetResult();
    }

    public bool Cancel(string id)
    {
        if (!_live.TryGetValue(id, out var live) || live.Cancel == null) return false;
        lock (live)
        {
            if (live.Ending) return false;
            live.Cancelled = true;
        }
        live.Cancel();
        return true;
    }

    public void Seen(string id) => Run("UPDATE Jobs SET Seen = 1 WHERE Id = $id", ("$id", id));

    public Task WaitAsync(string id, TimeSpan atMost) => _live.TryGetValue(id, out var live) ? Task.WhenAny(live.Ended.Task, Task.Delay(atMost)) : Task.CompletedTask;

    // ------------------------------------------------------------------ reading

    private const string Columns = "Id, Kind, Title, Page, Background, User, Status, StartedAt, FinishedAt, Message, Seen, Result IS NOT NULL";

    public Job? Get(string id) => WithProgress(Query($"SELECT {Columns} FROM Jobs WHERE Id = $id", Map, ("$id", id))).FirstOrDefault();

    public List<Job> Running() => _live.Values.Select(l => l.Job).Where(j => j.Background).OrderBy(j => j.StartedAt).ToList();

    /// <summary>The newest background job of these kinds, for a page that was left and opened again.</summary>
    public Job? Latest(string[] kinds) => kinds.Length == 0 ? null
        : WithProgress(Query($"SELECT {Columns} FROM Jobs WHERE Background = 1 AND Kind IN ({Names(kinds)}) ORDER BY Seq DESC LIMIT 1", Map, Args(kinds))).FirstOrDefault();

    /// <param name="show">all, background, running or failed</param>
    public (List<Job> Jobs, int Total) List(string? show, string? search, int skip, int take)
    {
        var where = show switch
        {
            "background" => "Background = 1",
            "running" => "Status = 'running'",
            "failed" => "Status IN ('failed', 'interrupted')",
            _ => "1 = 1"
        };
        var args = new List<(string, object?)>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            where += " AND (Title LIKE $q ESCAPE '\\' OR Message LIKE $q ESCAPE '\\' OR User LIKE $q ESCAPE '\\')";
            args.Add(("$q", "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%"));
        }
        var total = Query($"SELECT COUNT(*) FROM Jobs WHERE {where}", r => r.GetInt32(0), args.ToArray())[0];
        args.AddRange(new (string, object?)[] { ("$take", take), ("$skip", skip) });
        return (WithProgress(Query($"SELECT {Columns} FROM Jobs WHERE {where} ORDER BY Seq DESC LIMIT $take OFFSET $skip", Map, args.ToArray())), total);
    }

    public JobResult? Result(string id) => Query("SELECT ResultStatus, ResultType, Result FROM Jobs WHERE Id = $id AND Result IS NOT NULL", r =>
    {
        try { return new JobResult(r.GetInt32(0), r.IsDBNull(1) ? null : r.GetString(1), Unzip(_protector.Unprotect((byte[])r.GetValue(2)))); }
        catch (System.Security.Cryptography.CryptographicException) { return null; } // written under another Windows account
    }, ("$id", id)).FirstOrDefault();

    /// <summary>The whole log for a spreadsheet, newest first.</summary>
    public string Csv()
    {
        // A leading = + - @ would run as a formula when the file is opened
        static string Cell(string? s) => "\"" + (s is { Length: > 0 } && "=+-@\t\r".Contains(s[0]) ? "'" + s : s ?? "").Replace("\"", "\"\"") + "\"";
        var csv = new StringBuilder("\uFEFFStarted (UTC),Finished (UTC),Who,Action,Status,Message,Background,Id\r\n");
        foreach (var j in List(null, null, 0, KeepEntries).Jobs)
            csv.Append(string.Join(',', Cell(j.StartedAt.ToString("yyyy-MM-dd HH:mm:ss")), Cell(j.FinishedAt?.ToString("yyyy-MM-dd HH:mm:ss")), Cell(j.User), Cell(j.Title), Cell(j.Status), Cell(j.Message), Cell(j.Background ? "yes" : "no"), Cell(j.Id))).Append("\r\n");
        return csv.ToString();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Rows of running jobs, with what only this process knows: progress and whether they can stop.</summary>
    private List<Job> WithProgress(List<Job> jobs) => jobs.Select(j => j.Status == "running" && _live.TryGetValue(j.Id, out var live) ? live.Job : j).ToList();

    private static Job Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0), Kind = r.GetString(1), Title = r.GetString(2), Page = r.IsDBNull(3) ? null : r.GetString(3), Background = r.GetInt32(4) == 1, User = r.GetString(5),
        Status = r.GetString(6), StartedAt = Time(r.GetString(7)), FinishedAt = r.IsDBNull(8) ? null : Time(r.GetString(8)), Message = r.IsDBNull(9) ? null : r.GetString(9),
        Seen = r.GetInt32(10) == 1, HasResult = r.GetInt32(11) == 1
    };

    private static string Stamp(DateTime at) => at.ToString("O");
    private static DateTime Time(string s) => DateTime.Parse(s, null, System.Globalization.DateTimeStyles.RoundtripKind);
    private static string? Short(string? s, int max) => s is { } && s.Length > max ? s[..max] + "…" : s;
    private static string Names(string[] items) => string.Join(", ", items.Select((_, i) => "$k" + i));
    private static (string, object?)[] Args(string[] items) => items.Select((k, i) => ("$k" + i, (object?)k)).ToArray();

    private static byte[] Zip(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest)) gz.Write(data);
        return ms.ToArray();
    }

    private static byte[] Unzip(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress)) gz.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>A log that can't be written must not stop the work it describes.</summary>
    private void Try(Action write)
    {
        try { write(); } catch (Exception ex) { _logger.LogError(ex, "The activity log could not be written"); }
    }

    private void Run(string sql, params (string Name, object? Value)[] args)
    {
        using var connection = _db.Open();
        using var command = Command(connection, sql, args);
        command.ExecuteNonQuery();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] args)
    {
        using var connection = _db.Open();
        using var command = Command(connection, sql, args);
        using var reader = command.ExecuteReader();
        var list = new List<T>();
        while (reader.Read()) list.Add(map(reader));
        return list;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, (string Name, object? Value)[] args)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}

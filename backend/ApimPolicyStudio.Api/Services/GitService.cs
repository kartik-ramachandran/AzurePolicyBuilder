using System.Text;
using System.Text.RegularExpressions;
using ApimPolicyStudio.Core.Services;
using Microsoft.AspNetCore.DataProtection;

namespace ApimPolicyStudio.Api.Services;

public sealed class GitConnection
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string RepoUrl { get; set; } = string.Empty;
    public string Branch { get; set; } = "main";
    /// <summary>Folder holding the checkout: an existing clone, or where the studio clones to.</summary>
    public string LocalPath { get; set; } = string.Empty;
    /// <summary>APIOps folder inside the repo, e.g. "Global".</summary>
    public string ApimFolder { get; set; } = string.Empty;
    /// <summary>Environment config inside the repo, e.g. "configuration.dev.yaml".</summary>
    public string ConfigFile { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string AuthorEmail { get; set; } = string.Empty;
    public bool HasToken { get; set; }
    public DateTime? TokenSetAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed record GitConnectionInput(
    string? Name, string? RepoUrl, string? Branch, string? LocalPath, string? ApimFolder,
    string? ConfigFile, string? AuthorName, string? AuthorEmail,
    /// <summary>null = keep the stored token, "" = remove it, anything else = replace it.</summary>
    string? Token);

public sealed record GitFileStatus(string Path, string Status, bool InApimFolder);

public sealed record GitStatus(
    bool Cloned, string? CurrentBranch, int Ahead, int Behind, string? Upstream,
    string? LastCommit, List<GitFileStatus> Changes, string? ApimFolderPath, bool ApimFolderExists,
    string? ConfigFilePath, bool ConfigFileExists, List<string> LocalBranches);

public sealed record GitOperationResult(bool Ok, string Message, string Log, GitStatus? Status);

/// <summary>
/// Stores repo connections in SQLite and runs git against them. Deliberately has no push:
/// the studio clones, pulls, branches and commits; the developer pushes.
/// </summary>
public sealed class GitService
{
    private readonly StudioDatabase _db;
    private readonly IDataProtector _protector;
    private readonly string _defaultCloneRoot;
    private readonly SemaphoreSlim _gitLock = new(1, 1);

    public GitService(StudioDatabase db, IDataProtectionProvider protection, string storageDirectory)
    {
        _db = db;
        _protector = protection.CreateProtector("ApimPolicyStudio.GitToken.v1");
        _defaultCloneRoot = Path.Combine(storageDirectory, "repos");
    }

    public string DefaultCloneRoot => _defaultCloneRoot;

    // ------------------------------------------------------------------ connections

    public List<GitConnection> List()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, RepoUrl, Branch, LocalPath, ApimFolder, ConfigFile, AuthorName, AuthorEmail, TokenProtected IS NOT NULL, TokenSetAt, CreatedAt, UpdatedAt FROM GitConnections ORDER BY Name COLLATE NOCASE";
        using var r = cmd.ExecuteReader();
        var list = new List<GitConnection>();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    public GitConnection? Get(string id) => List().FirstOrDefault(x => x.Id == id);

    private static GitConnection Read(Microsoft.Data.Sqlite.SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        RepoUrl = r.GetString(2),
        Branch = r.GetString(3),
        LocalPath = r.GetString(4),
        ApimFolder = r.GetString(5),
        ConfigFile = r.GetString(6),
        AuthorName = r.GetString(7),
        AuthorEmail = r.GetString(8),
        HasToken = r.GetBoolean(9),
        TokenSetAt = r.IsDBNull(10) ? null : DateTime.Parse(r.GetString(10)).ToUniversalTime(),
        CreatedAt = DateTime.Parse(r.GetString(11)).ToUniversalTime(),
        UpdatedAt = DateTime.Parse(r.GetString(12)).ToUniversalTime()
    };

    public (GitConnection? Connection, string? Error) Save(string? id, GitConnectionInput input)
    {
        var existing = id != null ? Get(id) : null;
        if (id != null && existing == null) return (null, "Connection not found.");

        var repoUrl = (input.RepoUrl ?? existing?.RepoUrl ?? string.Empty).Trim();
        var urlError = ValidateRepoUrl(repoUrl);
        if (urlError != null) return (null, urlError);

        var name = (input.Name ?? existing?.Name ?? string.Empty).Trim();
        if (name.Length == 0) name = RepoNameFromUrl(repoUrl);

        var branch = (input.Branch ?? existing?.Branch ?? "main").Trim();
        if (!IsSafeRef(branch)) return (null, "Branch name is not valid.");

        var localPath = (input.LocalPath ?? existing?.LocalPath ?? string.Empty).Trim();
        if (localPath.Length == 0) localPath = Path.Combine(_defaultCloneRoot, SafeFolderName(name));
        localPath = Path.GetFullPath(localPath);

        var apimFolder = NormaliseRelative(input.ApimFolder ?? existing?.ApimFolder ?? string.Empty);
        var configFile = NormaliseRelative(input.ConfigFile ?? existing?.ConfigFile ?? string.Empty);
        if (apimFolder == null || configFile == null) return (null, "APIM folder and config file must be paths inside the repo.");

        var email = (input.AuthorEmail ?? existing?.AuthorEmail ?? string.Empty).Trim();
        if (email.Length > 0 && !Regex.IsMatch(email, @"^[^@\s<>]+@[^@\s<>]+$")) return (null, "Author email is not valid.");
        var author = (input.AuthorName ?? existing?.AuthorName ?? string.Empty).Trim().Replace("<", "").Replace(">", "");

        var now = DateTime.UtcNow.ToString("O");
        var newId = existing?.Id ?? Guid.NewGuid().ToString("N")[..12];

        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = existing == null
                ? "INSERT INTO GitConnections (Id, Name, RepoUrl, Branch, LocalPath, ApimFolder, ConfigFile, AuthorName, AuthorEmail, CreatedAt, UpdatedAt) VALUES ($id,$n,$u,$b,$p,$a,$c,$an,$ae,$now,$now)"
                : "UPDATE GitConnections SET Name=$n, RepoUrl=$u, Branch=$b, LocalPath=$p, ApimFolder=$a, ConfigFile=$c, AuthorName=$an, AuthorEmail=$ae, UpdatedAt=$now WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", newId);
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$u", repoUrl);
            cmd.Parameters.AddWithValue("$b", branch);
            cmd.Parameters.AddWithValue("$p", localPath);
            cmd.Parameters.AddWithValue("$a", apimFolder);
            cmd.Parameters.AddWithValue("$c", configFile);
            cmd.Parameters.AddWithValue("$an", author);
            cmd.Parameters.AddWithValue("$ae", email);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
        if (input.Token != null)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            var token = input.Token.Trim();
            cmd.CommandText = "UPDATE GitConnections SET TokenProtected=$t, TokenSetAt=$ts WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", newId);
            cmd.Parameters.AddWithValue("$t", token.Length == 0 ? DBNull.Value : _protector.Protect(token));
            cmd.Parameters.AddWithValue("$ts", token.Length == 0 ? DBNull.Value : now);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return (Get(newId), null);
    }

    public bool Delete(string id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM GitConnections WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    private string? GetToken(string id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT TokenProtected FROM GitConnections WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        var v = cmd.ExecuteScalar() as string;
        if (string.IsNullOrEmpty(v)) return null;
        try { return _protector.Unprotect(v); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    // ------------------------------------------------------------------ git operations

    public async Task<GitStatus> StatusAsync(GitConnection conn, bool fetch, CancellationToken ct)
    {
        if (!IsRepo(conn.LocalPath))
        {
            return new GitStatus(false, null, 0, 0, null, null, new(), null, false, null, false, new());
        }
        if (fetch)
        {
            await RunGitAsync(conn, new[] { "fetch", "--prune", "origin" }, ct, TimeSpan.FromMinutes(2));
        }
        var branch = (await RunGitAsync(conn, new[] { "rev-parse", "--abbrev-ref", "HEAD" }, ct)).Output.Trim();
        var upstreamRes = await RunGitAsync(conn, new[] { "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}" }, ct);
        string? upstream = upstreamRes.ExitCode == 0 ? upstreamRes.Output.Trim() : null;
        int ahead = 0, behind = 0;
        if (upstream != null)
        {
            var counts = (await RunGitAsync(conn, new[] { "rev-list", "--left-right", "--count", "HEAD...@{u}" }, ct)).Output.Trim().Split('\t', ' ');
            if (counts.Length >= 2) { int.TryParse(counts[0], out ahead); int.TryParse(counts[^1], out behind); }
        }
        var last = (await RunGitAsync(conn, new[] { "log", "-1", "--format=%h %s (%an, %ar)" }, ct)).Output.Trim();

        var porcelain = (await RunGitAsync(conn, new[] { "-c", "core.quotepath=false", "status", "--porcelain=v1", "--untracked-files=all" }, ct)).Output;
        var apimPrefix = conn.ApimFolder.Length == 0 ? string.Empty : conn.ApimFolder.TrimEnd('/') + "/";
        var changes = new List<GitFileStatus>();
        foreach (var line in porcelain.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length < 4) continue;
            var code = line[..2];
            var path = line[3..].Trim().Trim('"');
            var arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) path = path[(arrow + 4)..];
            changes.Add(new GitFileStatus(path, DescribeStatus(code), apimPrefix.Length == 0 || path.StartsWith(apimPrefix, StringComparison.OrdinalIgnoreCase)));
        }

        var branches = (await RunGitAsync(conn, new[] { "for-each-ref", "--format=%(refname:short)", "refs/heads" }, ct)).Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        var apimPath = ApimFolderPath(conn);
        var configPath = ConfigFilePath(conn);
        return new GitStatus(true, branch, ahead, behind, upstream, last, changes,
            apimPath, Directory.Exists(apimPath), configPath, configPath != null && File.Exists(configPath), branches);
    }

    public string ApimFolderPath(GitConnection conn) =>
        conn.ApimFolder.Length == 0 ? conn.LocalPath : Path.GetFullPath(Path.Combine(conn.LocalPath, conn.ApimFolder));

    public string? ConfigFilePath(GitConnection conn) =>
        conn.ConfigFile.Length == 0 ? null : Path.GetFullPath(Path.Combine(conn.LocalPath, conn.ConfigFile));

    /// <summary>Checks the URL and token against the remote without touching disk.</summary>
    public async Task<GitOperationResult> TestAsync(GitConnection conn, CancellationToken ct)
    {
        var res = await RunGitAsync(conn, new[] { "ls-remote", "--heads", conn.RepoUrl }, ct, TimeSpan.FromSeconds(45), workingDirectory: Path.GetTempPath());
        if (res.ExitCode != 0) return new(false, "Could not reach the repository with these settings.", res.Output, null);
        var heads = res.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('\t').LastOrDefault()?.Trim().Replace("refs/heads/", "")).Where(b => !string.IsNullOrEmpty(b)).ToList();
        var hasBranch = heads.Contains(conn.Branch);
        return new(true, hasBranch
            ? $"Connected. {heads.Count} branch(es); '{conn.Branch}' exists."
            : $"Connected, but branch '{conn.Branch}' was not found. Branches: {string.Join(", ", heads.Take(10))}", string.Empty, null);
    }

    public async Task<GitOperationResult> CloneOrPullAsync(GitConnection conn, CancellationToken ct)
    {
        await _gitLock.WaitAsync(ct);
        try
        {
            var log = new StringBuilder();
            if (!IsRepo(conn.LocalPath))
            {
                if (Directory.Exists(conn.LocalPath) && Directory.EnumerateFileSystemEntries(conn.LocalPath).Any())
                {
                    return new(false, $"{conn.LocalPath} exists, is not empty and is not a git checkout. Pick an empty folder or an existing clone.", string.Empty, null);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(conn.LocalPath)!);
                var clone = await RunGitAsync(conn, new[] { "clone", "--branch", conn.Branch, "--", conn.RepoUrl, conn.LocalPath }, ct, TimeSpan.FromMinutes(10), workingDirectory: Path.GetDirectoryName(conn.LocalPath));
                log.Append(clone.Output);
                if (clone.ExitCode != 0) return new(false, "Clone failed.", log.ToString(), null);
                return new(true, $"Cloned {conn.Branch} into {conn.LocalPath}.", log.ToString(), await StatusAsync(conn, false, ct));
            }

            if (!await RemoteMatchesAsync(conn, ct))
            {
                return new(false, "The folder is a git checkout of a different repository than this connection.", string.Empty, null);
            }
            var fetch = await RunGitAsync(conn, new[] { "fetch", "--prune", "origin" }, ct, TimeSpan.FromMinutes(5));
            log.Append(fetch.Output);
            if (fetch.ExitCode != 0) return new(false, "Fetch failed.", log.ToString(), null);
            var pull = await RunGitAsync(conn, new[] { "pull", "--ff-only" }, ct, TimeSpan.FromMinutes(5));
            log.Append(pull.Output);
            if (pull.ExitCode != 0)
            {
                return new(false, "Pull failed. The branch may have diverged or have no upstream; nothing was merged or reset.", log.ToString(), await StatusAsync(conn, false, ct));
            }
            return new(true, "Pulled (fast-forward only).", log.ToString(), await StatusAsync(conn, false, ct));
        }
        finally { _gitLock.Release(); }
    }

    public async Task<GitOperationResult> CheckoutAsync(GitConnection conn, string branch, bool create, CancellationToken ct)
    {
        if (!IsSafeRef(branch)) return new(false, "Branch name is not valid.", string.Empty, null);
        if (!IsRepo(conn.LocalPath)) return new(false, "Clone the repository first.", string.Empty, null);
        await _gitLock.WaitAsync(ct);
        try
        {
            var args = create ? new[] { "switch", "-c", branch } : new[] { "switch", branch };
            var res = await RunGitAsync(conn, args, ct);
            return new(res.ExitCode == 0, res.ExitCode == 0 ? (create ? $"Created and switched to {branch}." : $"Switched to {branch}.") : "Switch failed.", res.Output, await StatusAsync(conn, false, ct));
        }
        finally { _gitLock.Release(); }
    }

    public async Task<string> DiffAsync(GitConnection conn, string path, CancellationToken ct)
    {
        if (!IsRepo(conn.LocalPath) || NormaliseRelative(path) is not { } rel) return string.Empty;
        var tracked = await RunGitAsync(conn, new[] { "-c", "core.quotepath=false", "diff", "HEAD", "--", rel }, ct);
        if (tracked.Output.Trim().Length > 0) return Truncate(tracked.Output);
        var full = Path.GetFullPath(Path.Combine(conn.LocalPath, rel));
        if (full.StartsWith(Path.GetFullPath(conn.LocalPath), StringComparison.OrdinalIgnoreCase) && File.Exists(full))
        {
            return Truncate("(new file)\n" + await File.ReadAllTextAsync(full, ct));
        }
        return string.Empty;
    }

    /// <summary>
    /// Stages ONLY the named paths (or, with none given, the changes inside the APIM folder) and
    /// commits them. Never pushes.
    /// </summary>
    public async Task<GitOperationResult> CommitAsync(GitConnection conn, string message, List<string>? paths, CancellationToken ct)
    {
        if (!IsRepo(conn.LocalPath)) return new(false, "Clone the repository first.", string.Empty, null);
        message = message.Trim();
        if (message.Length == 0) return new(false, "A commit message is required.", string.Empty, null);
        if (conn.AuthorName.Length == 0 || conn.AuthorEmail.Length == 0) return new(false, "Set the commit author name and email in this connection first.", string.Empty, null);

        await _gitLock.WaitAsync(ct);
        try
        {
            var status = await StatusAsync(conn, false, ct);
            var allowed = status.Changes.Select(c => c.Path).ToHashSet(StringComparer.Ordinal);
            List<string> toStage;
            if (paths is { Count: > 0 })
            {
                var bad = paths.Where(p => !allowed.Contains(p)).ToList();
                if (bad.Count > 0) return new(false, $"Not a changed file: {string.Join(", ", bad.Take(5))}", string.Empty, status);
                toStage = paths;
            }
            else
            {
                toStage = status.Changes.Where(c => c.InApimFolder).Select(c => c.Path).ToList();
            }
            if (toStage.Count == 0) return new(false, "Nothing to commit.", string.Empty, status);

            var log = new StringBuilder();
            foreach (var chunk in toStage.Chunk(50))
            {
                var add = await RunGitAsync(conn, new[] { "add", "--all", "--" }.Concat(chunk), ct);
                log.Append(add.Output);
                if (add.ExitCode != 0) return new(false, "git add failed.", log.ToString(), status);
            }
            // --only <paths>: commit exactly these, even if something else was already staged
            var commitArgs = new List<string> { "-c", $"user.name={conn.AuthorName}", "-c", $"user.email={conn.AuthorEmail}", "commit", "-m", message, "--only", "--" };
            commitArgs.AddRange(toStage);
            var commit = await RunGitAsync(conn, commitArgs, ct);
            log.Append(commit.Output);
            if (commit.ExitCode != 0) return new(false, "Commit failed.", log.ToString(), await StatusAsync(conn, false, ct));
            var sha = (await RunGitAsync(conn, new[] { "rev-parse", "--short", "HEAD" }, ct)).Output.Trim();
            return new(true, $"Committed {toStage.Count} file(s) as {sha} on {status.CurrentBranch}. Not pushed.", log.ToString(), await StatusAsync(conn, false, ct));
        }
        finally { _gitLock.Release(); }
    }

    // ------------------------------------------------------------------ helpers

    private async Task<bool> RemoteMatchesAsync(GitConnection conn, CancellationToken ct)
    {
        var remote = (await RunGitAsync(conn, new[] { "remote", "get-url", "origin" }, ct)).Output.Trim();
        static string Norm(string u) => Regex.Replace(u.Trim().ToLowerInvariant(), @"(\.git)?/?$", "").Replace("://www.", "://");
        return Norm(StripUserInfo(remote)) == Norm(conn.RepoUrl);
    }

    private static string StripUserInfo(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.UserInfo.Length > 0 ? url.Replace(u.UserInfo + "@", "") : url;

    private async Task<ProcessResult> RunGitAsync(GitConnection conn, IEnumerable<string> args, CancellationToken ct, TimeSpan? timeout = null, string? workingDirectory = null)
    {
        var env = new Dictionary<string, string>
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "never",
            ["GIT_ASKPASS"] = "",
            ["SSH_ASKPASS"] = ""
        };
        var token = GetToken(conn.Id);
        var cfg = new List<(string Key, string Value)>
        {
            // Never fall back to the machine's stored credentials (on this PC that is the work identity)
            ("credential.helper", "")
        };
        if (token != null && Uri.TryCreate(conn.RepoUrl, UriKind.Absolute, out var repoUri))
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));
            cfg.Add(($"http.{repoUri.Scheme}://{repoUri.Host}/.extraheader", "AUTHORIZATION: basic " + basic));
        }
        // GIT_CONFIG_* env (git >= 2.31): config that is neither on the command line nor written to .git/config
        env["GIT_CONFIG_COUNT"] = cfg.Count.ToString();
        for (var i = 0; i < cfg.Count; i++)
        {
            env[$"GIT_CONFIG_KEY_{i}"] = cfg[i].Key;
            env[$"GIT_CONFIG_VALUE_{i}"] = cfg[i].Value;
        }

        string Redact(string line)
        {
            if (token != null) line = line.Replace(token, "***");
            return Regex.Replace(line, @"(https?://)[^/@\s]+@", "$1***@");
        }

        return await ProcessRunner.RunAsync("git", args, workingDirectory ?? conn.LocalPath, env, timeout ?? TimeSpan.FromSeconds(60), Redact, ct: ct);
    }

    private static bool IsRepo(string path) =>
        Directory.Exists(Path.Combine(path, ".git")) || File.Exists(Path.Combine(path, ".git"));

    private static string? ValidateRepoUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            return "Repository URL must be an https:// clone URL.";
        if (u.UserInfo.Length > 0)
            return "Leave credentials out of the URL — put the token in the token field instead.";
        return null;
    }

    private static string RepoNameFromUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
            ? Regex.Replace(u.Segments.LastOrDefault()?.Trim('/') ?? "repo", @"\.git$", "")
            : "repo";

    private static string SafeFolderName(string name) =>
        Regex.Replace(name, @"[^A-Za-z0-9._-]+", "-").Trim('-') is { Length: > 0 } s ? s : "repo";

    /// <summary>Relative path inside the repo using forward slashes, or null if it escapes the repo.</summary>
    private static string? NormaliseRelative(string path)
    {
        var p = path.Trim().Replace('\\', '/').Trim('/');
        if (p.Length == 0) return string.Empty;
        if (Path.IsPathRooted(p) || p.Split('/').Any(s => s == ".." )) return null;
        return p;
    }

    private static bool IsSafeRef(string name) =>
        name.Length is > 0 and < 200 && !name.StartsWith('-') && !name.StartsWith('/') && !name.EndsWith('/') &&
        !name.EndsWith(".lock") && !name.Contains("..") && !name.Contains("@{") &&
        Regex.IsMatch(name, @"^[A-Za-z0-9._/\-]+$");

    private static string DescribeStatus(string code) => code switch
    {
        "??" => "untracked",
        _ when code.Contains('D') => "deleted",
        _ when code.Contains('A') => "added",
        _ when code.Contains('R') => "renamed",
        _ when code.Contains('U') => "conflict",
        _ => "modified"
    };

    private static string Truncate(string s) => s.Length > 200_000 ? s[..200_000] + "\n… (truncated)" : s;
}

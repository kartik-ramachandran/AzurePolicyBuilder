using System.Text;
using ApimPolicyStudio.Core.Models;

namespace ApimPolicyStudio.Core.Services;

public sealed class FileChange
{
    public string Path { get; set; } = string.Empty;
    /// <summary>added | modified | deleted | unchanged</summary>
    public string Status { get; set; } = string.Empty;
    public string? Before { get; set; }
    public string? After { get; set; }
    public int LinesAdded { get; set; }
    public int LinesRemoved { get; set; }
}

public sealed class ExportDiff
{
    public string TargetFolder { get; set; } = string.Empty;
    public bool TargetExists { get; set; }
    public List<FileChange> Changes { get; set; } = new();
    public int Added => Changes.Count(c => c.Status == "added");
    public int Modified => Changes.Count(c => c.Status == "modified");
    public int Deleted => Changes.Count(c => c.Status == "deleted");
    public int Unchanged => Changes.Count(c => c.Status == "unchanged");
}

/// <summary>
/// Compares the generated APIOps definitions with a folder in a local repo checkout
/// (e.g. C:\Code\contoso-apim\Global) and writes them there on request. It never runs git —
/// committing and pushing stays with the developer, the pipeline takes it from there.
/// </summary>
public sealed class RepoExportService
{
    private static readonly string[] ManagedRoots =
    {
        "apis/", "backends/", "named values/", "policy fragments/", "products/", "tags/", "version sets/", "schemas/"
    };

    private readonly ApimProjectGeneratorService _generator;

    public RepoExportService(ApimProjectGeneratorService generator)
    {
        _generator = generator;
    }

    public async Task<ExportDiff> DiffAsync(ApimProject project, string targetFolder, bool includeContent, bool detectDeletes)
    {
        var root = System.IO.Path.GetFullPath(targetFolder);
        var generated = await _generator.GenerateProjectStructureAsync(project);
        var diff = new ExportDiff { TargetFolder = root, TargetExists = Directory.Exists(root) };

        var existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (diff.TargetExists)
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var rel = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel == "policy.xml" || ManagedRoots.Any(r => rel.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
                {
                    existing[rel] = file;
                }
            }
        }

        foreach (var (path, content) in generated.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var change = new FileChange { Path = path, After = includeContent ? content : null };
            if (existing.TryGetValue(path, out var full))
            {
                var before = await File.ReadAllTextAsync(full);
                change.Status = Normalize(before) == Normalize(content) ? "unchanged" : "modified";
                if (change.Status == "modified")
                {
                    if (includeContent) change.Before = before;
                    (change.LinesAdded, change.LinesRemoved) = LineDelta(before, content);
                }
                existing.Remove(path);
            }
            else
            {
                change.Status = "added";
                change.LinesAdded = content.Split('\n').Length;
            }
            diff.Changes.Add(change);
        }

        if (detectDeletes)
        {
            // Only resources the project knows about can be "deleted" — files for things that
            // the studio never loaded (other types, other teams' APIs) are left alone.
            foreach (var (rel, full) in existing)
            {
                var before = includeContent ? await File.ReadAllTextAsync(full) : null;
                diff.Changes.Add(new FileChange { Path = rel, Status = "deleted", Before = before, LinesRemoved = before?.Split('\n').Length ?? 0 });
            }
        }

        return diff;
    }

    public async Task<ExportDiff> WriteAsync(ApimProject project, string targetFolder, IEnumerable<string>? onlyPaths, bool applyDeletes)
    {
        var diff = await DiffAsync(project, targetFolder, includeContent: false, detectDeletes: applyDeletes);
        var generated = await _generator.GenerateProjectStructureAsync(project);
        var filter = onlyPaths?.ToHashSet(StringComparer.Ordinal);
        Directory.CreateDirectory(diff.TargetFolder);

        foreach (var change in diff.Changes)
        {
            if (filter != null && !filter.Contains(change.Path)) continue;
            var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(diff.TargetFolder, change.Path));
            if (!full.StartsWith(diff.TargetFolder, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Refusing to write outside the target folder: {change.Path}");
            }

            switch (change.Status)
            {
                case "added":
                case "modified":
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
                    await File.WriteAllTextAsync(full, generated[change.Path], new UTF8Encoding(false));
                    break;
                case "deleted" when applyDeletes:
                    File.Delete(full);
                    break;
            }
        }
        return await DiffAsync(project, targetFolder, includeContent: false, detectDeletes: applyDeletes);
    }

    private static string Normalize(string s) => s.TrimStart('\uFEFF').Replace("\r\n", "\n").TrimEnd();

    private static (int Added, int Removed) LineDelta(string before, string after)
    {
        var a = Normalize(before).Split('\n');
        var b = Normalize(after).Split('\n');
        // LCS-based line diff, bounded so huge specs stay cheap
        if ((long)a.Length * b.Length > 4_000_000)
        {
            var setA = a.ToHashSet();
            var setB = b.ToHashSet();
            return (b.Count(l => !setA.Contains(l)), a.Count(l => !setB.Contains(l)));
        }
        var dp = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        for (var j = b.Length - 1; j >= 0; j--)
            dp[i, j] = a[i] == b[j] ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);
        var common = dp[0, 0];
        return (b.Length - common, a.Length - common);
    }
}

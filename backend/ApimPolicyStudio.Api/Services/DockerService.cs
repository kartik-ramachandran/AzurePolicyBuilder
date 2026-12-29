using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApimPolicyStudio.Api.Jobs;

namespace ApimPolicyStudio.Api.Services;

public sealed class DockerJob
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public string Kind { get; init; } = string.Empty;
    public string Status { get; set; } = "running"; // running | succeeded | failed
    public DateTime StartedAt { get; init; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public int? ExitCode { get; set; }
    public string? Message { get; set; }
    internal readonly ConcurrentQueue<string> Lines = new();
    internal int LineCount;
    /// <summary>Its entry in the activity log.</summary>
    internal string LogId = "";

    public void Add(string line)
    {
        Lines.Enqueue(line);
        if (Interlocked.Increment(ref LineCount) > 4000) Lines.TryDequeue(out _);
    }
}

public sealed record DockerSettings(string ImageName, string ContainerName, int HostPort, string? ContextPath);

public sealed record DockerStatus(
    bool DockerAvailable, string? DockerVersion, string? Error, bool RunningInContainer,
    string ContextPath, bool DockerfileFound,
    bool ImageExists, string? ImageCreated, string? ImageSize,
    bool ContainerExists, string? ContainerState, string? ContainerStartedAt, string? Url,
    DockerSettings Settings, object? ActiveJob);

public sealed record DockerRunRequest(bool CopyWorkspace = true, bool IncludeLocalOverrides = false, int? HostPort = null);

/// <summary>
/// Builds the studio image from this repo and runs it on the local Docker engine. Local only:
/// the port is published on 127.0.0.1, there is no registry push and nothing is sent to Azure.
/// </summary>
public sealed class DockerService
{
    public const string DefaultImage = "apim-policy-studio:local";
    public const string DefaultContainer = "apim-policy-studio-local";
    public const string DataVolume = "apim-policy-studio-data";
    private const string Label = "com.apimpolicystudio.managed=true";

    private readonly string _contextPath;
    private readonly string _storageDirectory;
    private readonly ILogger<DockerService> _logger;
    private readonly JobService _jobs;
    private DockerJob? _job;
    private readonly object _jobLock = new();
    private int _hostPort = 8090;

    public DockerService(IConfiguration config, IWebHostEnvironment env, string storageDirectory, ILogger<DockerService> logger, JobService jobs)
    {
        _jobs = jobs;
        _storageDirectory = storageDirectory;
        _logger = logger;
        _contextPath = config["Docker:ContextPath"] is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : FindRepoRoot(env.ContentRootPath) ?? env.ContentRootPath;
        if (int.TryParse(config["Docker:HostPort"], out var p) && p is > 1024 and < 65536) _hostPort = p;
    }

    public static bool RunningInContainer => Environment.GetEnvironmentVariable("APIM_STUDIO_CONTAINER") == "1";

    private DockerSettings Settings => new(DefaultImage, DefaultContainer, _hostPort, _contextPath);

    private static string? FindRepoRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Dockerfile")) && Directory.Exists(Path.Combine(dir.FullName, "frontend"))) return dir.FullName;
        }
        return null;
    }

    public DockerJob? Job(string id) => _job?.Id == id ? _job : null;

    public object? JobSummary(DockerJob? j, int fromLine = 0) => j == null ? null : new
    {
        j.Id, j.Kind, j.Status, j.StartedAt, j.FinishedAt, j.ExitCode, j.Message,
        totalLines = j.LineCount,
        lines = j.Lines.ToArray().Skip(Math.Max(0, fromLine - Math.Max(0, j.LineCount - j.Lines.Count))).ToArray()
    };

    public async Task<DockerStatus> StatusAsync(CancellationToken ct)
    {
        var dockerfile = File.Exists(Path.Combine(_contextPath, "Dockerfile"));
        if (RunningInContainer)
        {
            return new DockerStatus(false, null, "This studio is itself running inside the container; manage it from the studio on your machine.", true,
                _contextPath, dockerfile, false, null, null, false, null, null, null, Settings, null);
        }

        var version = await Docker(new[] { "version", "--format", "{{.Server.Version}}" }, ct, TimeSpan.FromSeconds(20));
        if (version.ExitCode != 0)
        {
            var err = version.Output.Contains("Could not start", StringComparison.Ordinal)
                ? "The docker CLI is not installed or not on PATH."
                : "Docker is installed but the engine is not answering. Start Docker Desktop.";
            return new DockerStatus(false, null, err, false, _contextPath, dockerfile, false, null, null, false, null, null, null, Settings, JobSummary(_job));
        }

        var image = await Docker(new[] { "image", "inspect", DefaultImage, "--format", "{{.Created}}|{{.Size}}" }, ct);
        string? created = null, size = null;
        if (image.ExitCode == 0)
        {
            var parts = image.Output.Trim().Split('|');
            created = parts.ElementAtOrDefault(0);
            if (long.TryParse(parts.ElementAtOrDefault(1), out var bytes)) size = $"{bytes / 1024d / 1024d:0} MB";
        }

        var container = await Docker(new[] { "container", "inspect", DefaultContainer, "--format", "{{.State.Status}}|{{.State.StartedAt}}|{{json .HostConfig.PortBindings}}" }, ct);
        string? state = null, started = null, url = null;
        if (container.ExitCode == 0)
        {
            var parts = container.Output.Trim().Split('|', 3);
            state = parts.ElementAtOrDefault(0);
            started = parts.ElementAtOrDefault(1);
            var m = Regex.Match(parts.ElementAtOrDefault(2) ?? string.Empty, "\"HostPort\":\"(\\d+)\"");
            if (m.Success) url = $"http://localhost:{m.Groups[1].Value}";
        }

        return new DockerStatus(true, version.Output.Trim(), null, false, _contextPath, dockerfile,
            image.ExitCode == 0, created, size, container.ExitCode == 0, state, started, state == "running" ? url : null, Settings, JobSummary(_job));
    }

    public (DockerJob? Job, string? Error) StartBuild()
    {
        if (RunningInContainer) return (null, "Not available inside the container.");
        if (!File.Exists(Path.Combine(_contextPath, "Dockerfile"))) return (null, $"No Dockerfile in {_contextPath}.");
        var job = TryStartJob("build");
        if (job == null) return (null, "Another Docker job is still running.");

        _ = Task.Run(async () =>
        {
            var res = await ProcessRunner.RunAsync("docker",
                new[] { "build", "--progress=plain", "--label", Label, "-t", DefaultImage, "." },
                _contextPath,
                new Dictionary<string, string> { ["DOCKER_BUILDKIT"] = "1" },
                TimeSpan.FromMinutes(30), onLine: job.Add);
            Finish(job, res.ExitCode, res.ExitCode == 0 ? $"Built {DefaultImage}." : res.TimedOut ? "Build timed out." : "Build failed — see the log.");
        });
        return (job, null);
    }

    public async Task<(DockerJob? Job, string? Error)> StartRunAsync(DockerRunRequest request, string workspaceJson, CancellationToken ct)
    {
        if (RunningInContainer) return (null, "Not available inside the container.");
        var port = request.HostPort ?? _hostPort;
        if (port is < 1025 or > 65535) return (null, "Host port must be between 1025 and 65535.");
        _hostPort = port;
        var image = await Docker(new[] { "image", "inspect", DefaultImage, "--format", "{{.Id}}" }, ct);
        if (image.ExitCode != 0) return (null, "Build the image first.");

        var job = TryStartJob("run");
        if (job == null) return (null, "Another Docker job is still running.");

        string? seedFile = null;
        if (request.CopyWorkspace)
        {
            seedFile = Path.Combine(Path.GetTempPath(), $"apim-studio-seed-{job.Id}.json");
            await File.WriteAllTextAsync(seedFile, SanitiseWorkspace(workspaceJson, request.IncludeLocalOverrides), ct);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                job.Add($"$ docker rm -f {DefaultContainer}");
                await Docker(new[] { "rm", "-f", DefaultContainer }, CancellationToken.None, onLine: job.Add);

                var create = new List<string>
                {
                    "create", "--name", DefaultContainer, "--label", Label,
                    // 127.0.0.1 only: the container is reachable from this machine and nowhere else
                    "-p", $"127.0.0.1:{port}:8080",
                    "-v", $"{DataVolume}:/data",
                    "--add-host", "host.docker.internal:host-gateway",
                    "-e", $"APIM_STUDIO_PUBLIC_PORT={port}",
                    DefaultImage
                };
                job.Add("$ docker " + string.Join(' ', create));
                var created = await Docker(create, CancellationToken.None, onLine: job.Add);
                if (created.ExitCode != 0) { Finish(job, created.ExitCode, "Could not create the container."); return; }

                if (seedFile != null)
                {
                    job.Add("$ docker cp <workspace> " + DefaultContainer + ":/seed/gateway-workspace.json");
                    var cp = await Docker(new[] { "cp", seedFile, $"{DefaultContainer}:/seed/gateway-workspace.json" }, CancellationToken.None, onLine: job.Add);
                    if (cp.ExitCode != 0) { Finish(job, cp.ExitCode, "Could not copy the workspace into the container."); return; }
                }

                job.Add($"$ docker start {DefaultContainer}");
                var start = await Docker(new[] { "start", DefaultContainer }, CancellationToken.None, onLine: job.Add);
                if (start.ExitCode != 0) { Finish(job, start.ExitCode, "Container failed to start."); return; }

                // Wait for the app inside to answer
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                for (var i = 0; i < 40; i++)
                {
                    try
                    {
                        var r = await http.GetAsync($"http://localhost:{port}/api/templates");
                        if (r.IsSuccessStatusCode) { Finish(job, 0, $"Running at http://localhost:{port}"); return; }
                    }
                    catch { /* not up yet */ }
                    await Task.Delay(1000);
                }
                var logs = await Docker(new[] { "logs", "--tail", "60", DefaultContainer }, CancellationToken.None);
                foreach (var l in logs.Output.Split('\n')) job.Add(l);
                Finish(job, 1, "Container started but the studio inside did not answer within 40 s — see the log.");
            }
            catch (Exception ex)
            {
                Finish(job, 1, ex.Message);
            }
            finally
            {
                if (seedFile != null) try { File.Delete(seedFile); } catch { /* temp */ }
            }
        }, CancellationToken.None);
        return (job, null);
    }

    public async Task<(bool Ok, string Message)> StopAsync(bool remove, CancellationToken ct)
    {
        if (RunningInContainer) return (false, "Not available inside the container.");
        var res = await Docker(remove ? new[] { "rm", "-f", DefaultContainer } : new[] { "stop", DefaultContainer }, ct, TimeSpan.FromSeconds(60));
        return (res.ExitCode == 0, res.ExitCode == 0 ? (remove ? "Container removed." : "Container stopped.") : res.Output.Trim());
    }

    public async Task<(bool Ok, string Message)> StartExistingAsync(CancellationToken ct)
    {
        if (RunningInContainer) return (false, "Not available inside the container.");
        var res = await Docker(new[] { "start", DefaultContainer }, ct, TimeSpan.FromSeconds(60));
        return (res.ExitCode == 0, res.ExitCode == 0 ? "Container started." : res.Output.Trim());
    }

    public async Task<string> LogsAsync(int tail, CancellationToken ct)
    {
        if (RunningInContainer) return string.Empty;
        var res = await Docker(new[] { "logs", "--timestamps", "--tail", Math.Clamp(tail, 10, 2000).ToString(), DefaultContainer }, ct);
        return res.Output;
    }

    /// <summary>Removes the data volume (the container's own SQLite db and workspace).</summary>
    public async Task<(bool Ok, string Message)> ResetDataAsync(CancellationToken ct)
    {
        if (RunningInContainer) return (false, "Not available inside the container.");
        await Docker(new[] { "rm", "-f", DefaultContainer }, ct);
        var res = await Docker(new[] { "volume", "rm", DataVolume }, ct);
        return (res.ExitCode == 0 || res.Output.Contains("no such volume", StringComparison.OrdinalIgnoreCase), "Container and its data volume removed.");
    }

    // ---------------------------------------------------------------- internals

    /// <summary>Copies the project; drops local overrides (secret values, test keys) unless asked to keep them.</summary>
    private static string SanitiseWorkspace(string json, bool includeOverrides)
    {
        if (includeOverrides) return json;
        using var doc = JsonDocument.Parse(json);
        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "namedValueOverrides", "backendOverrides", "serviceUrlOverrides", "subscriptions" };
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (drop.Contains(p.Name)) continue;
                p.WriteTo(w);
            }
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private DockerJob? TryStartJob(string kind)
    {
        lock (_jobLock)
        {
            if (_job is { Status: "running" }) return null;
            _job = new DockerJob { Kind = kind };
            _job.LogId = _jobs.Begin("docker-" + kind, kind == "build" ? "Build the Docker image" : "Run the Docker container", "/settings?tab=docker", background: true).Id;
            return _job;
        }
    }

    private void Finish(DockerJob job, int exitCode, string message)
    {
        job.ExitCode = exitCode;
        job.Status = exitCode == 0 ? "succeeded" : "failed";
        job.Message = message;
        job.FinishedAt = DateTime.UtcNow;
        job.Add(message);
        _jobs.End(job.LogId, exitCode == 0 ? "done" : "failed", message);
        _logger.LogInformation("Docker {Kind} job {Id} {Status}", job.Kind, job.Id, job.Status);
    }

    private static Task<ProcessResult> Docker(IEnumerable<string> args, CancellationToken ct, TimeSpan? timeout = null, Action<string>? onLine = null) =>
        ProcessRunner.RunAsync("docker", args, null, null, timeout ?? TimeSpan.FromSeconds(30), onLine: onLine, ct: ct);
}

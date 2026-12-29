using ApimPolicyStudio.Api.Services;
using ApimPolicyStudio.Core.Gateway;
using Microsoft.AspNetCore.Mvc;

namespace ApimPolicyStudio.Api.Controllers;

public record GitCheckoutRequest(string Branch, bool Create);
public record GitCommitRequest(string Message, List<string>? Paths);

/// <summary>Settings: git repositories (clone / pull / branch / commit — never push) and the local Docker container.</summary>
[ApiController]
[Route("api/settings")]
public class SettingsController : ControllerBase
{
    private readonly GitService _git;
    private readonly DockerService _docker;
    private readonly GatewayWorkspaceStore _workspace;

    public SettingsController(GitService git, DockerService docker, GatewayWorkspaceStore workspace)
    {
        _git = git;
        _docker = docker;
        _workspace = workspace;
    }

    // ------------------------------------------------------------------ git

    [HttpGet("git")]
    public ActionResult ListConnections() => Ok(new { connections = _git.List(), defaultCloneRoot = _git.DefaultCloneRoot });

    [HttpPost("git")]
    public ActionResult Create([FromBody] GitConnectionInput input)
    {
        var (conn, error) = _git.Save(null, input);
        return error != null ? BadRequest(new { error }) : Ok(conn);
    }

    [HttpPut("git/{id}")]
    public ActionResult Update(string id, [FromBody] GitConnectionInput input)
    {
        var (conn, error) = _git.Save(id, input);
        if (error == "Connection not found.") return NotFound(new { error });
        return error != null ? BadRequest(new { error }) : Ok(conn);
    }

    /// <summary>Forgets the connection and its token. The checkout on disk is left alone.</summary>
    [HttpDelete("git/{id}")]
    public ActionResult Delete(string id) => _git.Delete(id) ? NoContent() : NotFound();

    [HttpPost("git/{id}/test")]
    public async Task<ActionResult> Test(string id, CancellationToken ct) =>
        _git.Get(id) is { } c ? Ok(await _git.TestAsync(c, ct)) : NotFound();

    [HttpGet("git/{id}/status")]
    public async Task<ActionResult> Status(string id, [FromQuery] bool fetch, CancellationToken ct) =>
        _git.Get(id) is { } c ? Ok(await _git.StatusAsync(c, fetch, ct)) : NotFound();

    [HttpPost("git/{id}/sync")]
    public async Task<ActionResult> Sync(string id, CancellationToken ct) =>
        _git.Get(id) is { } c ? Ok(await _git.CloneOrPullAsync(c, ct)) : NotFound();

    [HttpPost("git/{id}/checkout")]
    public async Task<ActionResult> Checkout(string id, [FromBody] GitCheckoutRequest request, CancellationToken ct) =>
        _git.Get(id) is { } c ? Ok(await _git.CheckoutAsync(c, request.Branch.Trim(), request.Create, ct)) : NotFound();

    [HttpGet("git/{id}/diff")]
    public async Task<ActionResult> Diff(string id, [FromQuery] string path, CancellationToken ct) =>
        _git.Get(id) is { } c ? Ok(new { path, diff = await _git.DiffAsync(c, path, ct) }) : NotFound();

    [HttpPost("git/{id}/commit")]
    public async Task<ActionResult> Commit(string id, [FromBody] GitCommitRequest request, CancellationToken ct) =>
        _git.Get(id) is { } c ? Ok(await _git.CommitAsync(c, request.Message, request.Paths, ct)) : NotFound();

    // ------------------------------------------------------------------ docker

    [HttpGet("docker")]
    public async Task<ActionResult> DockerStatus(CancellationToken ct) => Ok(await _docker.StatusAsync(ct));

    [HttpPost("docker/build")]
    public ActionResult Build()
    {
        var (job, error) = _docker.StartBuild();
        return error != null ? Conflict(new { error }) : Ok(_docker.JobSummary(job));
    }

    [HttpPost("docker/run")]
    public async Task<ActionResult> Run([FromBody] DockerRunRequest request, CancellationToken ct)
    {
        var (job, error) = await _docker.StartRunAsync(request, _workspace.ExportJson(), ct);
        return error != null ? Conflict(new { error }) : Ok(_docker.JobSummary(job));
    }

    [HttpGet("docker/jobs/{id}")]
    public ActionResult Job(string id, [FromQuery] int from = 0) =>
        _docker.Job(id) is { } j ? Ok(_docker.JobSummary(j, from)) : NotFound();

    [HttpPost("docker/start")]
    public async Task<ActionResult> Start(CancellationToken ct) => Result(await _docker.StartExistingAsync(ct));

    [HttpPost("docker/stop")]
    public async Task<ActionResult> Stop([FromQuery] bool remove, CancellationToken ct) => Result(await _docker.StopAsync(remove, ct));

    [HttpPost("docker/reset-data")]
    public async Task<ActionResult> ResetData(CancellationToken ct) => Result(await _docker.ResetDataAsync(ct));

    [HttpGet("docker/logs")]
    public async Task<ActionResult> Logs([FromQuery] int tail = 200, CancellationToken ct = default) =>
        Ok(new { logs = await _docker.LogsAsync(tail, ct) });

    private ActionResult Result((bool Ok, string Message) r) => r.Ok ? Ok(new { message = r.Message }) : BadRequest(new { error = r.Message });
}

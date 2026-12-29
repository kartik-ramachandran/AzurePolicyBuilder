using System.Text;
using ApimPolicyStudio.Api.Jobs;
using Microsoft.AspNetCore.Mvc;

namespace ApimPolicyStudio.Api.Controllers;

/// <summary>Background jobs and the activity log. There is deliberately no way to delete an entry.</summary>
[ApiController]
[Route("api/jobs")]
public class JobsController(JobService jobs) : ControllerBase
{
    [HttpGet]
    public ActionResult List([FromQuery] string? show, [FromQuery] string? search, [FromQuery] int skip = 0, [FromQuery] int take = 50)
    {
        var (list, total) = jobs.List(show, search, Math.Max(0, skip), Math.Clamp(take, 1, 200));
        return Ok(new { jobs = list, total });
    }

    [HttpGet("running")]
    public ActionResult Running() => Ok(jobs.Running());

    /// <summary>The newest job of these kinds (comma-separated), or nothing.</summary>
    [HttpGet("latest")]
    public ActionResult Latest([FromQuery] string kinds) => Ok(new { job = jobs.Latest(kinds.Split(',', StringSplitOptions.RemoveEmptyEntries).Take(20).ToArray()) });

    [HttpGet("{id}")]
    public ActionResult Get(string id) => jobs.Get(id) is { } j ? Ok(j) : NotFound(new { error = "That job is no longer in the log." });

    /// <summary>Exactly what the action answered, status included.</summary>
    [HttpGet("{id}/result")]
    public ActionResult Result(string id)
    {
        if (jobs.Result(id) is not { } r) return NotFound(new { error = "The result of that job is no longer kept." });
        Response.StatusCode = r.Status;
        return r.Body.Length == 0 ? new EmptyResult() : new FileContentResult(r.Body, r.ContentType ?? "application/octet-stream");
    }

    [HttpPost("{id}/cancel")]
    public ActionResult Cancel(string id) => jobs.Cancel(id) ? NoContent() : Conflict(new { error = "That job has already ended or can't be stopped." });

    [HttpPost("{id}/seen")]
    public ActionResult Seen(string id) { jobs.Seen(id); return NoContent(); }

    [HttpGet("export")]
    public ActionResult Export() => File(Encoding.UTF8.GetBytes(jobs.Csv()), "text/csv", $"policy-studio-activity-{DateTime.Now:yyyy-MM-dd}.csv");
}

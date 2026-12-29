using ApimPolicyStudio.Api.Jobs;
using ApimPolicyStudio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace ApimPolicyStudio.Api.Controllers;

/// <summary>API Tester: sends requests, keeps results and runs load tests.</summary>
[ApiController]
[Route("api/tester")]
public class TesterController(TesterService tester) : ControllerBase
{
    /// <summary>This process, whatever port a proxy or container shows to the browser.</summary>
    private string Self => $"{Request.Scheme}://localhost:{HttpContext.Connection.LocalPort}";

    [HttpPost("send")]
    public async Task<ActionResult> Send([FromBody] SendInput input, CancellationToken ct)
    {
        try { return Ok(await tester.SendAsync(input, Self, ct)); }
        catch (TesterException ex) { return BadRequest(new { error = ex.Message }); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new EmptyResult(); }
    }

    /// <summary>Sends a whole collection. Started as a job, the results so far are at runs/{job id}.</summary>
    [HttpPost("run")]
    public async Task<ActionResult> Run([FromBody] RunInput input, CancellationToken ct)
    {
        try { return Ok(await tester.RunAsync(input, Self, Request.Headers[ActionLogMiddleware.IdHeader].FirstOrDefault(), ct)); }
        catch (TesterException ex) { return BadRequest(new { error = ex.Message }); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new EmptyResult(); }
    }

    [HttpGet("runs/{id}")]
    public ActionResult RunResults(string id) => Ok(tester.RunResults(id));

    [HttpGet("results")]
    public ActionResult Results()
    {
        var results = tester.Results();
        return Ok(new { summary = TesterService.Summarise(results), results });
    }

    [HttpGet("results/{id}")]
    public ActionResult Result(string id) => tester.Result(id) is { } r ? Ok(r) : NotFound(new { error = "That result is no longer kept." });

    [HttpDelete("results")]
    public ActionResult ClearResults() { tester.ClearResults(); return NoContent(); }

    [HttpPost("load")]
    public ActionResult StartLoad([FromBody] LoadInput input)
    {
        try { return Ok(tester.StartLoad(input, Self)); }
        catch (TesterException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>The running test (if any) and the finished ones, newest first.</summary>
    [HttpGet("load")]
    public ActionResult Loads() => Ok(new { current = tester.CurrentLoad(), finished = tester.Loads() });

    [HttpGet("load/{id}")]
    public ActionResult Load(string id) => tester.Load(id) is { } r ? Ok(r) : NotFound(new { error = "That load test is no longer kept." });

    [HttpPost("load/{id}/stop")]
    public ActionResult StopLoad(string id) { tester.StopLoad(id); return NoContent(); }

    [HttpDelete("load")]
    public ActionResult ClearLoads() { tester.ClearLoads(); return NoContent(); }
}

using ApimPolicyStudio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace ApimPolicyStudio.Api.Controllers;

/// <summary>AI assistant: provider settings (Claude, OpenAI, Azure, Ollama) and the assistant's calls.</summary>
[ApiController]
[Route("api/ai")]
public class AiController(AiService ai) : ControllerBase
{
    [HttpGet]
    public ActionResult Get() => Ok(ai.Get());

    [HttpPut("{provider}")]
    public Task<ActionResult> Save(string provider, [FromBody] AiProviderInput input) => Run(() => Task.FromResult<object>(ai.Save(provider, input)));

    [HttpDelete("{provider}")]
    public Task<ActionResult> Remove(string provider) => Run(() => Task.FromResult<object>(ai.Remove(provider)));

    [HttpPost("{provider}/test")]
    public Task<ActionResult> Test(string provider, [FromBody] AiProviderInput input, CancellationToken ct) =>
        Run(async () => new { message = await ai.TestAsync(provider, input, ct) });

    [HttpPost("{provider}/models")]
    public Task<ActionResult> Models(string provider, [FromBody] AiProviderInput input, CancellationToken ct) =>
        Run(async () => new { models = await ai.ModelsAsync(provider, input, ct) });

    [HttpPost("chat")]
    public Task<ActionResult> Chat([FromBody] AiChatRequest request, CancellationToken ct) =>
        Run(async () => new { text = await ai.ChatAsync(request.System, request.Prompt, ct) });

    private async Task<ActionResult> Run(Func<Task<object>> action)
    {
        try { return Ok(await action()); }
        catch (AiException ex) { return BadRequest(new { error = ex.Message }); }
    }
}

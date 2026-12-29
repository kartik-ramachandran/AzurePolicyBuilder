using Microsoft.AspNetCore.Mvc;
using ApimPolicyStudio.Core.Models;
using ApimPolicyStudio.Core.Services;

namespace ApimPolicyStudio.Api.Controllers;

[ApiController]
[Route("api/library")]
public class LibraryController : ControllerBase
{
    private readonly ArtifactLibraryService _library;

    public LibraryController(ArtifactLibraryService library)
    {
        _library = library;
    }

    [HttpGet("products")]
    public ActionResult<List<Product>> GetProducts()
    {
        return Ok(_library.GetProducts());
    }

    [HttpPost("products")]
    public ActionResult<Product> SaveProduct([FromBody] Product product)
    {
        if (string.IsNullOrWhiteSpace(product.Name))
        {
            return BadRequest(new { error = "Product name is required." });
        }
        return Ok(_library.SaveProduct(product));
    }

    [HttpDelete("products/{name}")]
    public ActionResult DeleteProduct(string name)
    {
        return _library.DeleteProduct(name) ? NoContent() : NotFound();
    }

    /// <summary>Secret values are never returned — the library only says whether one is stored.</summary>
    public const string SecretMask = "••••••••";

    [HttpGet("named-values")]
    public ActionResult<List<NamedValue>> GetNamedValues()
    {
        return Ok(_library.GetNamedValues().Select(Masked).ToList());
    }

    [HttpPost("named-values")]
    public ActionResult<NamedValue> SaveNamedValue([FromBody] NamedValue namedValue)
    {
        if (string.IsNullOrWhiteSpace(namedValue.Name))
        {
            return BadRequest(new { error = "Named value name is required." });
        }

        // Editing a secret without retyping it sends the mask back: keep the stored value
        if (namedValue.Secret && (namedValue.Value == SecretMask || string.IsNullOrEmpty(namedValue.Value)))
        {
            var existing = _library.GetNamedValues().FirstOrDefault(n => string.Equals(n.Name, namedValue.Name, StringComparison.OrdinalIgnoreCase));
            namedValue.Value = existing?.Value ?? string.Empty;
        }
        return Ok(Masked(_library.SaveNamedValue(namedValue)));
    }

    private static NamedValue Masked(NamedValue nv) => !nv.Secret ? nv : new NamedValue
    {
        Name = nv.Name,
        DisplayName = nv.DisplayName,
        Secret = true,
        Tags = nv.Tags,
        Value = string.IsNullOrEmpty(nv.Value) ? string.Empty : SecretMask
    };

    [HttpDelete("named-values/{name}")]
    public ActionResult DeleteNamedValue(string name)
    {
        return _library.DeleteNamedValue(name) ? NoContent() : NotFound();
    }
}

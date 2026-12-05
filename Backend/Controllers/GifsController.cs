using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SocialMediaWeb.Controllers;

[Authorize]
[ApiController]
[Route("api/Gifs")]
public sealed class GifsController(IConfiguration configuration) : ControllerBase
{
    // GIPHY requires requests from the browser. This is a public browser API key.
    [HttpGet("config")]
    public IActionResult Config()
    {
        Response.Headers.CacheControl = "private, no-store";
        var key = configuration["Giphy:ApiKey"]?.Trim();
        return Ok(new { enabled = !string.IsNullOrEmpty(key), apiKey = key ?? "" });
    }
}

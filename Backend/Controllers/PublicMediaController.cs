using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Controllers;

// Same-origin delivery keeps media on HTTPS and does not expose emulator credentials/ports.
[ApiController]
[Route("api/PublicMedia")]
public sealed class PublicMediaController(BlobServiceClient blobs, ApplicationDbContext db) : ControllerBase
{
    public static readonly HashSet<string> PublicContainers = new(StringComparer.Ordinal)
        { "post-images", "profile-images", "stories", "music", "ai-images" };

    [HttpGet("{container}/{**key}")]
    public async Task<IActionResult> Read(string container, string key, CancellationToken token)
    {
        if (!PublicContainers.Contains(container) || string.IsNullOrWhiteSpace(key) || key.Length > 512 ||
            key.Split('/').Any(part => part is "." or "..") || key.Contains('\\') || key.Any(char.IsControl)) return NotFound();
        var contentType = BlobStorageService.ContentTypeFor(key);
        if (!(contentType.StartsWith("image/") && contentType != "image/svg+xml") && !contentType.StartsWith("audio/") && !contentType.StartsWith("video/")) return NotFound();
        try
        {
            if (container is "post-images" or "ai-images" or "music")
            {
                var suffix = $"/{container}/{key}";
                if (await db.Posts.AnyAsync(p => p.HiddenAt != null &&
                    ((p.ImagePath != null && p.ImagePath.EndsWith(suffix)) ||
                     (p.MusicPath != null && p.MusicPath.EndsWith(suffix))), token)) return NotFound();
            }
            var blob = blobs.GetBlobContainerClient(container).GetBlobClient(key);
            if (container == "ai-images" && !key.StartsWith("labelled-ai-", StringComparison.Ordinal))
            {
                // Upgrade legacy studio blobs in place. Existing posts and download URLs still work.
                var properties = (await blob.GetPropertiesAsync(cancellationToken: token)).Value;
                if (!properties.Metadata.ContainsKey("studioLabel"))
                {
                    var original = await blob.DownloadContentAsync(token);
                    if (original.Value.Details.Metadata.ContainsKey("studioLabel"))
                    {
                        Response.Headers.CacheControl = "private, no-store";
                        return File(original.Value.Content.ToArray(), "image/png");
                    }
                    var labelled = GeneratedImageLabel.Apply(original.Value.Content.ToArray(), $"socialbutterfly:blob:{key}");
                    try
                    {
                        await blob.UploadAsync(new BinaryData(labelled), new BlobUploadOptions {
                            Conditions = new BlobRequestConditions { IfMatch = original.Value.Details.ETag },
                            Metadata = new Dictionary<string, string>(properties.Metadata) { ["studioLabel"] = "1" },
                            HttpHeaders = new BlobHttpHeaders { ContentType = "image/png" }
                        }, token);
                    }
                    catch (RequestFailedException conflict) when (conflict.Status == 412)
                    {
                        // A concurrent request updated the blob. Serve only a verified labelled version.
                        if (!(await blob.GetPropertiesAsync(cancellationToken: token)).Value.Metadata.ContainsKey("studioLabel"))
                            return StatusCode(StatusCodes.Status503ServiceUnavailable);
                    }
                }
                contentType = "image/png";
            }
            var stream = await blob.OpenReadAsync(new BlobOpenReadOptions(false), token);
            Response.Headers.CacheControl = "private, no-store";
            return File(stream, contentType, enableRangeProcessing: true);
        }
        catch (RequestFailedException error) when (error.Status == 404) { return NotFound(); }
    }
}

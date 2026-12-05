using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class AttachmentFiles(BlobServiceClient client) : IAttachmentFiles
{
    private BlobContainerClient Container => client.GetBlobContainerClient("private-attachments");
    public async Task UploadAsync(string key, IFormFile file, string contentType, CancellationToken token)
    {
        await Container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: token);
        await using var input = file.OpenReadStream();
        await Container.GetBlobClient(key).UploadAsync(input, new BlobUploadOptions {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType, CacheControl = "private, no-store" }
        }, token);
    }
    public Task<Stream> OpenReadAsync(string key, CancellationToken token) =>
        Container.GetBlobClient(key).OpenReadAsync(new BlobOpenReadOptions(false), token);
    public async Task DeleteAsync(string key, CancellationToken token) =>
        await Container.GetBlobClient(key).DeleteIfExistsAsync(cancellationToken: token);
}

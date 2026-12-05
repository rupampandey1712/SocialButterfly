namespace SocialMediaWeb.Services.Interfaces;

public interface IAttachmentFiles
{
    Task UploadAsync(string key, IFormFile file, string contentType, CancellationToken token);
    Task<Stream> OpenReadAsync(string key, CancellationToken token);
    Task DeleteAsync(string key, CancellationToken token);
}

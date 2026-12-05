namespace SocialMediaWeb.Services.Interfaces
{
    /// <summary>
    /// A text-to-image backend: a local ComfyUI server or NVIDIA's hosted image API.
    /// Chosen with the ImageGeneration:Provider setting ("ComfyUI" or "Nim").
    /// </summary>
    public interface IImageGenerator
    {
        /// <summary>"comfyui" or "nim" (shown by the Studio status endpoint).</summary>
        string Provider { get; }

        Task<bool> IsOnlineAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Generates one image. Throws InvalidOperationException/TimeoutException with a
        /// user-safe message on failure.
        /// </summary>
        Task<GeneratedImageData> GenerateAsync(string prompt, int width, int height, long seed,
            TimeSpan timeout, CancellationToken cancellationToken);
    }

    /// <summary>Image bytes plus the file extension that matches them ("png" or "jpg").</summary>
    public sealed record GeneratedImageData(byte[] Bytes, string Extension);
}

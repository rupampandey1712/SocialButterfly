using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes
{
    public static class ImageGeneratorRegistration
    {
        /// <summary>
        /// Registers the image backend picked by ImageGeneration:Provider: "Nim" for NVIDIA's hosted
        /// API (no model weights on our servers) or "ComfyUI" (default) for a local ComfyUI server.
        /// Used by both the API (status badge) and the Functions worker (generation).
        /// </summary>
        public static IServiceCollection AddImageGenerator(this IServiceCollection services, IConfiguration configuration)
        {
            if (string.Equals(configuration["ImageGeneration:Provider"], "Nim", StringComparison.OrdinalIgnoreCase))
            {
                services.AddHttpClient(NimImageClient.HttpClientName, client => NimImageClient.Configure(client, configuration))
                    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
                services.AddSingleton<IImageGenerator, NimImageClient>();
            }
            else
            {
                services.AddHttpClient(ComfyUiClient.HttpClientName, client => ComfyUiClient.Configure(client, configuration))
                    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
                services.AddSingleton<ComfyUiClient>();
                services.AddSingleton<IImageGenerator>(sp => sp.GetRequiredService<ComfyUiClient>());
            }
            return services;
        }
    }
}

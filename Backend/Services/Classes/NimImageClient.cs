using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes
{
    /// <summary>
    /// Text-to-image through NVIDIA's hosted image API (build.nvidia.com), so no model weights
    /// live on our servers. Defaults to FLUX.2-klein-4B (fast, 4 steps); FLUX.1-schnell, the
    /// model in the bundled ComfyUI workflow, also works via the Model setting.
    ///
    /// Settings (ImageGeneration:Nim:*): BaseUrl (default https://ai.api.nvidia.com/v1/genai/),
    /// Model (default black-forest-labs/flux.2-klein-4b), Steps (default 4) and ApiKey, which
    /// falls back to GenAI:ApiKey so one NVIDIA key (e.g. from Key Vault) covers text and images.
    /// </summary>
    public sealed class NimImageClient : IImageGenerator
    {
        public const string HttpClientName = "nim-images";
        private const string DefaultBaseUrl = "https://ai.api.nvidia.com/v1/genai/";
        private const string DefaultStatusUrl = "https://api.nvcf.nvidia.com/v2/nvcf/pexec/status/";

        public const string DefaultModel = "black-forest-labs/flux.2-klein-4b";

        // Each hosted model accepts only fixed sizes; requests are snapped to the closest aspect ratio.
        private static readonly (int Width, int Height)[] Flux2KleinSizes =
        [
            (1024, 1024), (832, 1248), (1248, 832), (880, 1184), (1184, 880), (944, 1104), (1104, 944),
            (800, 1328), (1328, 800), (752, 1392), (1392, 752), (720, 1456), (1456, 720),
            (688, 1504), (1504, 688), (672, 1568), (1568, 672)
        ];

        private static readonly (int Width, int Height)[] Flux1Sizes =
        [
            (1024, 1024), (768, 1344), (1344, 768), (832, 1216), (1216, 832), (896, 1152), (1152, 896)
        ];

        private readonly HttpClient _http;
        private readonly IConfiguration _configuration;
        private readonly ILogger<NimImageClient> _logger;

        public NimImageClient(IHttpClientFactory httpFactory, IConfiguration configuration, ILogger<NimImageClient> logger)
        {
            _http = httpFactory.CreateClient(HttpClientName);
            _configuration = configuration;
            _logger = logger;
        }

        public string Provider => "nim";

        public static void Configure(HttpClient client, IConfiguration configuration)
        {
            client.BaseAddress = new Uri((configuration["ImageGeneration:Nim:BaseUrl"] ?? DefaultBaseUrl).TrimEnd('/') + "/");
            // The overall deadline comes from the caller; this only guards a single hung request.
            client.Timeout = TimeSpan.FromMinutes(5);
        }

        private string? ApiKey =>
            NonEmpty(_configuration["ImageGeneration:Nim:ApiKey"]) ?? NonEmpty(_configuration["GenAI:ApiKey"]);

        private string Model => NonEmpty(_configuration["ImageGeneration:Nim:Model"]) ?? DefaultModel;

        private int Steps => int.TryParse(_configuration["ImageGeneration:Nim:Steps"], out var steps) && steps is >= 1 and <= 50 ? steps : 4;

        private string StatusUrl => (NonEmpty(_configuration["ImageGeneration:Nim:StatusUrl"]) ?? DefaultStatusUrl).TrimEnd('/') + "/";

        /// <summary>Configured = online. We don't ping a paid API just to draw a status badge.</summary>
        public Task<bool> IsOnlineAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiKey is not null);

        public static (int Width, int Height) SnapSize(string model, int width, int height)
        {
            var sizes = model.Contains("flux.2", StringComparison.OrdinalIgnoreCase) ? Flux2KleinSizes : Flux1Sizes;
            var ratio = Math.Log((double)width / height);
            return sizes.MinBy(size => Math.Abs(Math.Log((double)size.Width / size.Height) - ratio));
        }

        public async Task<GeneratedImageData> GenerateAsync(string prompt, int width, int height, long seed,
            TimeSpan timeout, CancellationToken cancellationToken)
        {
            var apiKey = ApiKey ?? throw new InvalidOperationException("The image generator is offline. Please try again later.");
            var (snappedWidth, snappedHeight) = SnapSize(Model, width, height);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, Model.TrimStart('/'))
                {
                    Content = JsonContent.Create(new
                    {
                        prompt,
                        width = snappedWidth,
                        height = snappedHeight,
                        // FLUX seeds are 32-bit unsigned.
                        seed = seed % 4_294_967_296L,
                        steps = Steps
                    })
                };
                Authorize(request, apiKey);
                var response = await _http.SendAsync(request, deadline.Token);

                // Long jobs answer 202 + NVCF-REQID; poll until the result is ready.
                while (response.StatusCode == HttpStatusCode.Accepted)
                {
                    var requestId = response.Headers.TryGetValues("NVCF-REQID", out var ids) ? ids.FirstOrDefault() : null;
                    response.Dispose();
                    if (string.IsNullOrEmpty(requestId))
                        throw new InvalidOperationException("The image generator failed to create this image.");
                    await Task.Delay(TimeSpan.FromSeconds(2), deadline.Token);
                    using var poll = new HttpRequestMessage(HttpMethod.Get, new Uri(StatusUrl + Uri.EscapeDataString(requestId)));
                    Authorize(poll, apiKey);
                    response = await _http.SendAsync(poll, deadline.Token);
                }

                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        // Log the status only: error bodies can echo the prompt.
                        _logger.LogWarning("NVIDIA image API returned HTTP {Status} for model {Model}", (int)response.StatusCode, Model);
                        throw new InvalidOperationException(response.StatusCode switch
                        {
                            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "The image generator isn't set up correctly. Please try again later.",
                            HttpStatusCode.TooManyRequests => "The image generator is busy. Please try again in a minute.",
                            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "The image generator rejected this request.",
                            _ => "The image generator failed to create this image."
                        });
                    }

                    var body = await response.Content.ReadFromJsonAsync<JsonObject>(deadline.Token);
                    return ReadArtifact(body);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("The image took too long to generate.");
            }
        }

        private GeneratedImageData ReadArtifact(JsonObject? body)
        {
            var artifact = (body?["artifacts"] as JsonArray)?.FirstOrDefault() as JsonObject;
            var finishReason = artifact?["finishReason"]?.GetValue<string>();
            if (string.Equals(finishReason, "CONTENT_FILTERED", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This image was blocked by the safety filter. Try a different prompt.");

            var base64 = artifact?["base64"]?.GetValue<string>();
            if (string.IsNullOrEmpty(base64) || (finishReason is not null && !string.Equals(finishReason, "SUCCESS", StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogWarning("NVIDIA image API returned no usable image (finishReason {FinishReason})", finishReason ?? "none");
                throw new InvalidOperationException("The image generator failed to create this image.");
            }

            var bytes = Convert.FromBase64String(base64);
            return new GeneratedImageData(bytes, IsPng(bytes) ? "png" : "jpg");
        }

        private static bool IsPng(byte[] bytes) =>
            bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;

        private static void Authorize(HttpRequestMessage request, string apiKey)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

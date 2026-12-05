using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

public class NimImageClientTests
{
    private static readonly byte[] Jpeg = CreateJpeg();

    private static byte[] CreateJpeg()
    {
        using var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Blue, 256, 128);
        return image.ToByteArray(ImageMagick.MagickFormat.Jpeg);
    }
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1 };

    [Fact]
    public async Task Generate_SendsSnappedRequest_AndReturnsJpeg()
    {
        var server = new FakeNim();
        var client = NewClient(server, ("ImageGeneration:Nim:ApiKey", "nim-key"));

        var image = await client.GenerateAsync("a koi pond", 768, 1152, 123, TimeSpan.FromSeconds(30), default);

        Assert.Equal(Jpeg, image.Bytes);
        Assert.Equal("jpg", image.Extension);
        Assert.Equal("/v1/genai/black-forest-labs/flux.2-klein-4b", server.Paths.Single());
        Assert.Equal("Bearer nim-key", server.Authorization);
        var body = JsonNode.Parse(server.Body!)!;
        Assert.Equal("a koi pond", body["prompt"]!.GetValue<string>());
        // Portrait 768x1152 (2:3) snaps to FLUX.2-klein's 832x1248.
        Assert.Equal(832, body["width"]!.GetValue<int>());
        Assert.Equal(1248, body["height"]!.GetValue<int>());
        Assert.Equal(123, body["seed"]!.GetValue<long>());
        Assert.Equal(4, body["steps"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("black-forest-labs/flux.2-klein-4b", 1152, 768, 1248, 832)]
    [InlineData("black-forest-labs/flux.2-klein-4b", 1024, 1024, 1024, 1024)]
    [InlineData("black-forest-labs/flux.1-schnell", 768, 1152, 832, 1216)]
    [InlineData("black-forest-labs/flux.1-schnell", 1152, 768, 1216, 832)]
    public void SnapSize_PicksClosestSupportedAspect(string model, int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.Equal((expectedWidth, expectedHeight), NimImageClient.SnapSize(model, width, height));
    }

    [Fact]
    public async Task Generate_PollsWhenAccepted_ThenReturnsPng()
    {
        var server = new FakeNim { AcceptFirst = true, Image = Png };
        var client = NewClient(server, ("ImageGeneration:Nim:ApiKey", "nim-key"));

        var image = await client.GenerateAsync("a koi pond", 1024, 1024, 1, TimeSpan.FromSeconds(30), default);

        Assert.Equal("png", image.Extension);
        Assert.Equal("/v2/nvcf/pexec/status/req-1", server.Paths[^1]);
        Assert.Equal("Bearer nim-key", server.Authorization);
    }

    [Fact]
    public async Task Generate_ContentFiltered_GivesFriendlyMessage()
    {
        var client = NewClient(new FakeNim { FinishReason = "CONTENT_FILTERED" }, ("ImageGeneration:Nim:ApiKey", "k"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GenerateAsync("x", 1024, 1024, 1, TimeSpan.FromSeconds(30), default));
        Assert.Contains("safety filter", error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "isn't set up")]
    [InlineData(HttpStatusCode.TooManyRequests, "busy")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "rejected")]
    [InlineData(HttpStatusCode.InternalServerError, "failed")]
    public async Task Generate_HttpErrors_BecomeSafeMessages(HttpStatusCode status, string expected)
    {
        var client = NewClient(new FakeNim { Status = status }, ("ImageGeneration:Nim:ApiKey", "k"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GenerateAsync("secret prompt", 1024, 1024, 1, TimeSpan.FromSeconds(30), default));
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("upstream detail", error.Message);
    }

    [Fact]
    public async Task Generate_SlowProvider_TimesOut()
    {
        var client = NewClient(new FakeNim { Delay = TimeSpan.FromSeconds(10) }, ("ImageGeneration:Nim:ApiKey", "k"));
        await Assert.ThrowsAsync<TimeoutException>(() =>
            client.GenerateAsync("x", 1024, 1024, 1, TimeSpan.FromMilliseconds(200), default));
    }

    [Fact]
    public async Task ApiKey_FallsBackToGenAiKey_AndMissingKeyMeansOffline()
    {
        Assert.False(await NewClient(new FakeNim()).IsOnlineAsync());

        var server = new FakeNim();
        var client = NewClient(server, ("GenAI:ApiKey", "shared-key"));
        Assert.True(await client.IsOnlineAsync());
        await client.GenerateAsync("x", 1024, 1024, 1, TimeSpan.FromSeconds(30), default);
        Assert.Equal("Bearer shared-key", server.Authorization);
        Assert.Equal("nim", client.Provider);
    }

    [Fact]
    public void Registration_PicksProviderFromConfiguration()
    {
        static IImageGenerator Resolve(string? provider)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ImageGeneration:Provider"] = provider })
                .Build();
            var services = new ServiceCollection().AddLogging().AddImageGenerator(configuration);
            services.AddSingleton<IConfiguration>(configuration);
            return services.BuildServiceProvider().GetRequiredService<IImageGenerator>();
        }

        Assert.IsType<NimImageClient>(Resolve("Nim"));
        Assert.IsType<ComfyUiClient>(Resolve(null));
        Assert.IsType<ComfyUiClient>(Resolve("ComfyUI"));
    }

    [Fact]
    public async Task Worker_WithNim_StoresLabelledPng()
    {
        await using var context = TestDbContextFactory.Create();
        context.Users.Add(new User { Id = 1, Name = "Ava" });
        context.GeneratedImages.Add(new GeneratedImage { Id = 9, UserId = 1, Prompt = "a koi pond", Style = "photo", Width = 1024, Height = 1024, Seed = 5 });
        await context.SaveChangesAsync();
        var server = new FakeNim();
        var blob = new FakeBlob();
        var worker = new ImageGenerationWorker(context, NewClient(server, ("ImageGeneration:Nim:ApiKey", "k")), blob,
            NullLogger<ImageGenerationWorker>.Instance);

        await worker.ProcessAsync(9, default);

        var job = context.GeneratedImages.Single();
        Assert.Equal(GeneratedImageStatus.Succeeded, job.Status);
        Assert.Equal("ai-images/labelled-ai-9.png", job.ImagePath);
        using var stored = new ImageMagick.MagickImage(blob.Bytes!);
        Assert.Equal(ImageMagick.MagickFormat.Png, stored.Format);
        Assert.Contains("socialbutterfly:image:9", stored.Comment);
        Assert.Contains("a koi pond, professional photograph", server.Body);
    }

    [Fact]
    public async Task Worker_WithoutNimKey_FailsWithOfflineMessage()
    {
        await using var context = TestDbContextFactory.Create();
        context.Users.Add(new User { Id = 1, Name = "Ava" });
        context.GeneratedImages.Add(new GeneratedImage { Id = 3, UserId = 1, Prompt = "anything", Width = 1024, Height = 1024, Seed = 1 });
        await context.SaveChangesAsync();
        var server = new FakeNim();
        var worker = new ImageGenerationWorker(context, NewClient(server), new FakeBlob(), NullLogger<ImageGenerationWorker>.Instance);

        await worker.ProcessAsync(3, default);

        var job = context.GeneratedImages.Single();
        Assert.Equal(GeneratedImageStatus.Failed, job.Status);
        Assert.Contains("offline", job.Error);
        Assert.Empty(server.Paths);
    }

    private static NimImageClient NewClient(FakeNim server, params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value))
            .Build();
        return new NimImageClient(new NimClientFactory(server, configuration), configuration, NullLogger<NimImageClient>.Instance);
    }

    private sealed class NimClientFactory(HttpMessageHandler handler, IConfiguration configuration) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            var client = new HttpClient(handler, disposeHandler: false);
            NimImageClient.Configure(client, configuration);
            return client;
        }
    }

    /// <summary>Stand-in for ai.api.nvidia.com and the NVCF status endpoint.</summary>
    private sealed class FakeNim : HttpMessageHandler
    {
        public bool AcceptFirst { get; init; }
        public string FinishReason { get; init; } = "SUCCESS";
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public TimeSpan Delay { get; init; }
        public byte[] Image { get; init; } = Jpeg;
        public List<string> Paths { get; } = [];
        public string? Authorization { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            Authorization = request.Headers.Authorization?.ToString();
            if (request.Content is not null) Body = await request.Content.ReadAsStringAsync(cancellationToken);
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            if (Status != HttpStatusCode.OK)
                return new HttpResponseMessage(Status) { Content = new StringContent("upstream detail: secret prompt") };
            if (AcceptFirst && Paths.Count == 1)
            {
                var accepted = new HttpResponseMessage(HttpStatusCode.Accepted);
                accepted.Headers.Add("NVCF-REQID", "req-1");
                return accepted;
            }

            var json = $"{{\"artifacts\":[{{\"base64\":\"{Convert.ToBase64String(Image)}\",\"finishReason\":\"{FinishReason}\",\"seed\":1}}]}}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeBlob : IBlobStorageService
    {
        public byte[]? Bytes { get; private set; }
        public Task<string> UploadAsync(IFormFile file, string containerName) => Task.FromResult(file.FileName);
        public Task DeleteAsync(string blobUrl, string containerName) => Task.CompletedTask;
        public string GetBlobUrl(string containerName, string blobName) => blobName;
        public string? ToPublicUrl(string? blobUrl) => blobUrl;
        public Task<string> UploadBytesAsync(byte[] content, string fileName, string containerName)
        {
            Bytes = content;
            return Task.FromResult($"{containerName}/{fileName}");
        }
    }
}

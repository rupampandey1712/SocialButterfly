using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Services.Classes
{
    /// <summary>
    /// Functions-side processing of one queued image job: run the ComfyUI workflow,
    /// store the result in Blob Storage ("ai-images") and update the job row.
    /// Idempotent: a redelivered message for a finished job does nothing.
    /// </summary>
    public sealed class ImageGenerationWorker
    {
        private static readonly TimeSpan GenerationTimeout = TimeSpan.FromMinutes(12);

        private readonly ApplicationDbContext _context;
        private readonly Interfaces.IImageGenerator _generator;
        private readonly Interfaces.IBlobStorageService _blobStorage;
        private readonly ILogger<ImageGenerationWorker> _logger;

        public ImageGenerationWorker(
            ApplicationDbContext context,
            Interfaces.IImageGenerator generator,
            Interfaces.IBlobStorageService blobStorage,
            ILogger<ImageGenerationWorker> logger)
        {
            _context = context;
            _generator = generator;
            _blobStorage = blobStorage;
            _logger = logger;
        }

        public async Task ProcessAsync(int jobId, CancellationToken cancellationToken)
        {
            var job = await _context.GeneratedImages.FirstOrDefaultAsync(g => g.Id == jobId, cancellationToken);
            if (job == null || job.Status is GeneratedImageStatus.Succeeded or GeneratedImageStatus.Failed)
            {
                return;
            }
            if (!await _context.Users.AnyAsync(u => u.Id == job.UserId && !u.IsDeleted && (u.Dob == default || u.Dob <= DateTime.UtcNow.Date.AddYears(-18)), cancellationToken)) return;

            job.Status = GeneratedImageStatus.Running;
            job.StartedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            try
            {
                var image = await _generator.GenerateAsync(ImageGenerationService.FullPrompt(job),
                    job.Width, job.Height, job.Seed, GenerationTimeout, cancellationToken);

                if (!await _context.GeneratedImages.AsNoTracking().AnyAsync(g => g.Id == jobId && g.User != null && !g.User.IsDeleted, cancellationToken)) return;

                var labelled = GeneratedImageLabel.Apply(image.Bytes, $"socialbutterfly:image:{job.Id}");
                job.ImagePath = await _blobStorage.UploadBytesAsync(labelled, $"labelled-ai-{job.Id}.png", ImageGenerationService.Container);
                job.Status = GeneratedImageStatus.Succeeded;
                _logger.LogInformation("Generated image {JobId} with {Provider} in {Seconds:0}s",
                    job.Id, _generator.Provider, (DateTime.UtcNow - job.StartedAt.Value).TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // GPU jobs are expensive: fail once with a friendly message instead of retrying blindly.
                _logger.LogWarning(ex, "Image job {JobId} failed", job.Id);
                job.Status = GeneratedImageStatus.Failed;
                job.Error = ex is InvalidOperationException or TimeoutException
                    ? ex.Message
                    : "Something went wrong while creating this image.";
            }

            job.CompletedAt = DateTime.UtcNow;
            try { await _context.SaveChangesAsync(CancellationToken.None); }
            catch (DbUpdateConcurrencyException)
            {
                if (await _context.GeneratedImages.AsNoTracking().AnyAsync(g => g.Id == jobId)) throw;
                // Account erasure won the race with a running image job. Do not resurrect its media.
                if (job.ImagePath != null) await _blobStorage.DeleteAsync(job.ImagePath, ImageGenerationService.Container);
            }
        }
    }
}

using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class AttachmentService(ApplicationDbContext db, IAttachmentFiles files)
{
    public const long MaximumBytes = 50L * 1024 * 1024;
    public async Task<AttachmentDto> UploadAsync(int ownerId, IFormFile file, CancellationToken token)
    {
        if (!await db.Users.AnyAsync(user => user.Id == ownerId && !user.IsDeleted, token)) throw new ArgumentException("A valid user is required.");
        var (type, contentType) = await ValidateAsync(file, token);
        var attachment = new MediaAttachment { OwnerId = ownerId, Type = type, ContentType = contentType, Size = file.Length,
            Name = Path.GetFileName(file.FileName.Replace('\\', '/'))[..Math.Min(Path.GetFileName(file.FileName.Replace('\\', '/')).Length, 200)] };
        attachment.BlobName = $"{attachment.Id:N}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
        await files.UploadAsync(attachment.BlobName, file, contentType, token);
        try { db.MediaAttachments.Add(attachment); await db.SaveChangesAsync(token); }
        catch { await files.DeleteAsync(attachment.BlobName, CancellationToken.None); throw; }
        return ToDto(attachment);
    }

    public async Task<(Stream Stream, string ContentType)?> OpenAsync(Guid id, int viewerId, CancellationToken token)
    {
        var attachment = await db.MediaAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, token);
        if (attachment == null) return null;
        var allowed = attachment.OwnerId == viewerId ||
            await db.ChatMessages.AnyAsync(m => m.AttachmentId == id && (m.SenderId == viewerId || m.ReceiverId == viewerId), token) ||
            await db.Comments.Where(c => c.AttachmentId == id).VisibleTo(db, viewerId).AnyAsync(token);
        if (!allowed) return null;
        return (await files.OpenReadAsync(attachment.BlobName, token), attachment.ContentType);
    }

    public async Task<bool> DeleteUnusedAsync(Guid id, int ownerId, CancellationToken token)
    {
        var asset = await db.MediaAttachments.FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == ownerId, token);
        if (asset == null || await db.ChatMessages.AnyAsync(m => m.AttachmentId == id, token) || await db.Comments.AnyAsync(c => c.AttachmentId == id, token)) return false;
        // SQL foreign keys prevent deletion if a concurrent send links the file.
        db.MediaAttachments.Remove(asset);
        try { await db.SaveChangesAsync(token); } catch (DbUpdateException) { return false; }
        await files.DeleteAsync(asset.BlobName, token);
        return true;
    }

    public static async Task ValidateOwnershipAsync(ApplicationDbContext context, int ownerId, Guid? id, CancellationToken token = default)
    {
        if (id.HasValue && !await context.MediaAttachments.AnyAsync(a => a.Id == id && a.OwnerId == ownerId, token))
            throw new ArgumentException("The attachment is unavailable or does not belong to you.");
    }
    public static AttachmentDto ToDto(MediaAttachment a) => new() { Id = a.Id, Type = a.Type, Name = a.Name, ContentType = a.ContentType, Size = a.Size };

    public static async Task<(string Type, string ContentType)> ValidateAsync(IFormFile file, CancellationToken token = default, long maximumBytes = MaximumBytes)
    {
        if (file.Length <= 0 || file.Length > maximumBytes) throw new ArgumentException($"Choose a file between 1 byte and {maximumBytes / 1024 / 1024} MB.");
        if (!MediaRules.IsImage(file) && !MediaRules.IsAudio(file) && !MediaRules.IsVideo(file)) throw new ArgumentException("Choose an image, GIF, video, or audio file.");
        await using var input = file.OpenReadStream();
        var bytes = new byte[64];
        var length = await input.ReadAtLeastAsync(bytes, 12, throwOnEndOfStream: false, cancellationToken: token);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        bool Starts(params byte[] prefix) => length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix);
        bool At(int offset, string word) => length >= offset + word.Length && System.Text.Encoding.ASCII.GetString(bytes, offset, word.Length) == word;
        var valid = ext switch {
            ".jpg" or ".jpeg" => Starts(255, 216, 255), ".png" => Starts(137, 80, 78, 71, 13, 10, 26, 10),
            ".gif" => At(0, "GIF87a") || At(0, "GIF89a"), ".webp" => At(0, "RIFF") && At(8, "WEBP"),
            ".avif" => At(4, "ftyp") && (At(8, "avif") || At(8, "avis")),
            ".mp4" or ".m4v" or ".m4a" => At(4, "ftyp"), ".mov" => At(4, "ftyp") || At(4, "moov") || At(4, "mdat") || At(4, "wide"),
            ".webm" or ".weba" => Starts(26, 69, 223, 163), ".ogg" or ".oga" or ".ogv" or ".opus" => At(0, "OggS"),
            ".wav" => At(0, "RIFF") && At(8, "WAVE"), ".flac" => At(0, "fLaC"),
            ".mp3" => At(0, "ID3") || (length > 1 && bytes[0] == 255 && (bytes[1] & 224) == 224),
            ".aac" => length > 1 && bytes[0] == 255 && (bytes[1] & 246) == 240, _ => false
        };
        if (!valid) throw new ArgumentException("The file contents do not match its media format.");
        var type = ext == ".gif" ? "gif" : MediaRules.IsImage(file) ? "image" : MediaRules.IsAudio(file) ? "audio" : "video";
        var mime = ext switch {
            ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", ".avif" => "image/avif",
            ".mp4" or ".m4v" => "video/mp4", ".mov" => "video/quicktime", ".webm" => "video/webm", ".ogv" => "video/ogg",
            ".mp3" => "audio/mpeg", ".m4a" => "audio/mp4", ".aac" => "audio/aac", ".wav" => "audio/wav", ".flac" => "audio/flac", ".weba" => "audio/webm", _ => "audio/ogg"
        };
        return (type, mime);
    }
}

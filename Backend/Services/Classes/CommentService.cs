using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes
{
    public class CommentService : ICommentService
    {
        private readonly ApplicationDbContext _dbContext;
        private readonly IBlobStorageService? _blobStorage;
        private readonly INotificationPublisher? _notifications;

        public CommentService(
            ApplicationDbContext dbContext,
            IBlobStorageService? blobStorage = null,
            INotificationPublisher? notifications = null)
        {
            _dbContext = dbContext;
            _blobStorage = blobStorage;
            _notifications = notifications;
        }

        public async Task<Comment> CreateCommentAsync(CreateCommentDto commentCreateDto)
        {
            if (commentCreateDto.GifId != null && (!System.Text.RegularExpressions.Regex.IsMatch(commentCreateDto.GifId, "\\A[A-Za-z0-9]{1,64}\\z") || commentCreateDto.AttachmentId != null))
                throw new ArgumentException("Choose one GIF or one attachment for your comment.");
            var userExists = await _dbContext.Users.AnyAsync(u => u.Id == commentCreateDto.UserId && !u.IsDeleted);
            // Commenting requires being able to see the post (private accounts, blocks, removals).
            var postExists = await Audience.CanSeePostAsync(_dbContext, commentCreateDto.PostId, commentCreateDto.UserId);
            if (!userExists || !postExists)
            {
                throw new ArgumentException("A valid user and post are required to create a comment.");
            }
            await AttachmentService.ValidateOwnershipAsync(_dbContext, commentCreateDto.UserId, commentCreateDto.AttachmentId);

            var comment = new Comment
            {
                Text = commentCreateDto.Text,
                AttachmentId = commentCreateDto.AttachmentId,
                GifId = commentCreateDto.GifId,
                UserId = commentCreateDto.UserId,
                PostId = commentCreateDto.PostId,
                CreatedAt = DateTime.UtcNow
            };

            _dbContext.Comments.Add(comment);
            await _dbContext.SaveChangesAsync();

            if (_notifications != null)
            {
                await _notifications.PublishAsync(NotificationTypes.PostCommented, comment.UserId, postId: comment.PostId, text: comment.Text);
            }

            return comment;
        }


        public async Task<List<CommentResponseDto>> GetPostCommentsAsync(int postId, int? viewerId)
        {
            var comments = await _dbContext.Comments
                .AsNoTracking()
                .Where(c => c.PostId == postId)
                .VisibleTo(_dbContext, viewerId)
                .OrderBy(c => c.CreatedAt)
                .Select(c => new CommentResponseDto
                {
                    Id = c.Id,
                    PostId = c.PostId,
                    Text = c.Text,
                    GifId = c.GifId,
                    Attachment = c.Attachment == null ? null : new AttachmentDto { Id = c.Attachment.Id, Type = c.Attachment.Type,
                        Name = c.Attachment.Name, ContentType = c.Attachment.ContentType, Size = c.Attachment.Size },
                    CreatedAt = c.CreatedAt,
                    IsHidden = c.HiddenAt != null,
                    User = c.User == null ? null : new PostAuthorDto
                    {
                        Id = c.User.Id,
                        Name = c.User.Name,
                        ImagePath = c.User.ImagePath
                    }
                })
                .ToListAsync();

            foreach (var comment in comments)
            {
                ResolveAuthorImage(comment);
            }

            return comments;
        }

        public async Task<CommentResponseDto> AddCommentAsync(CreateCommentDto commentCreateDto)
        {
            if ((string.IsNullOrWhiteSpace(commentCreateDto.Text) && commentCreateDto.AttachmentId == null && commentCreateDto.GifId == null) || commentCreateDto.Text?.Length > 500)
            {
                throw new ArgumentException("Add comment text or an attachment (up to 500 characters).");
            }

            var comment = await CreateCommentAsync(commentCreateDto);
            var author = await _dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == comment.UserId)
                .Select(u => new PostAuthorDto { Id = u.Id, Name = u.Name, ImagePath = u.ImagePath })
                .FirstOrDefaultAsync();

            var response = new CommentResponseDto
            {
                Id = comment.Id,
                PostId = comment.PostId,
                Text = comment.Text,
                GifId = comment.GifId,
                CreatedAt = comment.CreatedAt,
                User = author
            };
            if (comment.AttachmentId is Guid attachmentId)
                response.Attachment = AttachmentService.ToDto(await _dbContext.MediaAttachments.SingleAsync(a => a.Id == attachmentId));
            ResolveAuthorImage(response);
            return response;
        }

        private void ResolveAuthorImage(CommentResponseDto comment)
        {
            if (_blobStorage != null && comment.User != null)
            {
                comment.User.ImagePath = _blobStorage.ToPublicUrl(comment.User.ImagePath);
            }
        }

    }
}

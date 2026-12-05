using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Services.Interfaces
{
    public interface ICommentService
    {
        Task<Comment> CreateCommentAsync(CreateCommentDto commentCreateDto);
        Task<List<CommentResponseDto>> GetPostCommentsAsync(int postId, int? viewerId);
        Task<CommentResponseDto> AddCommentAsync(CreateCommentDto commentCreateDto);
    }
}

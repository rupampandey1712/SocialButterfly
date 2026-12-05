using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Services.Interfaces
{
    public interface IUserService
    {
        Task RegisterAsync(UserRegistrationDto registrationDto);

        Task<UserResponseDto> LoginAsync(UserLoginDto loginDto);
        
        Task<User> UpdateUserAsync(UserUpdateDto userUpdateDto);
        
        Task<User> FindById(int id);

        Task<UserProfileDto> GetProfileAsync(int userId, int? viewerId);

        Task<RegisterResponseDto> RegisterWithResultAsync(UserRegistrationDto registrationDto);

        Task<User?> FindByIdentifierAsync(string identifier);

        /// <summary>
        /// Issues a session after every account check. Throws <see cref="SocialMediaWeb.Security.MfaRequiredException"/>
        /// when the account has MFA and the second factor wasn't verified yet.
        /// </summary>
        UserResponseDto ToLoginResponse(User user, bool secondFactorVerified = false);

        /// <summary>Sign-up with a social identity: no password; the email is confirmed if the provider verified it.</summary>
        Task<RegisterResponseDto> RegisterExternalAsync(UserRegistrationDto registrationDto, ExternalIdentity external);

        Task<AvailabilityDto> CheckAvailabilityAsync(string? username, string? email, string? phone, string? name);

        Task<UserSettingsDto> GetSettingsAsync(int userId);

        Task<UserSettingsDto> UpdateSettingsAsync(int userId, UpdateSettingsDto dto);

        Task ChangePasswordAsync(int userId, ChangePasswordDto dto);
        
        Task<List<ResponseDto>> GetUserAsync();

        IQueryable<UserDto> Search(UserDto dto);
    }
}

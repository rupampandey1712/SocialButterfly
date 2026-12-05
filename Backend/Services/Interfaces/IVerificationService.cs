using SocialMediaWeb.Dtos;

namespace SocialMediaWeb.Services.Interfaces
{
    public interface IVerificationService
    {
        Task<SendCodeResponseDto> SendCodeAsync(SendCodeRequestDto request);

        /// <summary>
        /// Checks a code. Returns a signed-in session for the Login and Reset purposes,
        /// and null for Verify (the email/phone is simply marked as confirmed).
        /// </summary>
        Task<UserResponseDto?> ConfirmCodeAsync(ConfirmCodeRequestDto request);

        /// <summary>Sends a code to a new address for the signed-in member. Their email is unchanged until it is confirmed.</summary>
        Task<SendCodeResponseDto> StartEmailChangeAsync(int userId, string? newEmail);

        /// <summary>Checks the code and only then makes the new address the member's (confirmed) email.</summary>
        Task ConfirmEmailChangeAsync(int userId, string? newEmail, string? code);
    }

    /// <summary>
    /// Delivers a verification code. Email uses configured SMTP (smtp4dev locally).
    /// </summary>
    public interface IVerificationSender
    {
        Task SendAsync(VerificationCodeMessage message, CancellationToken cancellationToken = default);
    }
}

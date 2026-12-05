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
    }

    /// <summary>
    /// Delivers a verification code. Email uses configured SMTP (smtp4dev locally).
    /// </summary>
    public interface IVerificationSender
    {
        Task SendAsync(VerificationCodeMessage message, CancellationToken cancellationToken = default);
    }
}

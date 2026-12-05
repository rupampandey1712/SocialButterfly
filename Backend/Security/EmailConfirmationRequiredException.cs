namespace SocialMediaWeb.Security;

public sealed class EmailConfirmationRequiredException(string? email)
    : InvalidOperationException("Confirm your email before signing in.")
{
    public string? Target { get; } = email;
}

using System.Text;

namespace SocialMediaWeb.Security;

public static class PasswordSecurity
{
    public const int WorkFactor = 12;
    public static void ValidateNew(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < Services.Classes.IdentityRules.MinimumPasswordLength)
            throw new ArgumentException("Create a password at least 8 characters long.");
        if (Encoding.UTF8.GetByteCount(password) > 72 || password.Contains('\0'))
            throw new ArgumentException("Passwords must contain at most 72 UTF-8 bytes and no null characters.");
    }
    public static string Hash(string password)
    {
        ValidateNew(password);
        return BCrypt.Net.BCrypt.HashPassword(password, BCrypt.Net.BCrypt.GenerateSalt(WorkFactor));
    }
    public static bool Verify(string? password, string? hash)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 1024 || string.IsNullOrEmpty(hash)) return false;
        try { return BCrypt.Net.BCrypt.Verify(password, hash); }
        catch (Exception error) when (error is ArgumentException or FormatException or BCrypt.Net.SaltParseException) { return false; }
    }
    public static bool NeedsUpgrade(string hash) => hash.Split('$') is { Length: >= 4 } fields && int.TryParse(fields[2], out var cost) && cost < WorkFactor;
}

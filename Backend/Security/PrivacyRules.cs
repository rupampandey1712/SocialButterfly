namespace SocialMediaWeb.Security;

public static class PrivacyRules
{
    public const string PolicyVersion = "2026-11-27";
    public const int MinimumAge = 13;
    public static int Age(DateTime birthday, DateTime? today = null)
    {
        var date = (today ?? DateTime.UtcNow).Date;
        var age = date.Year - birthday.Year;
        return birthday.Date > date.AddYears(-age) ? age - 1 : age;
    }
    public static void ValidateBirthday(DateTime birthday)
    {
        if (birthday == default || birthday.Date > DateTime.UtcNow.Date || Age(birthday) is < MinimumAge or > 120)
            throw new ArgumentException("Enter a valid birthday. SocialButterfly is for people aged 13 and over.");
    }
    public static void ValidateAcceptance(bool terms, bool privacy, string? version)
    {
        if (!terms || !privacy || version != PolicyVersion)
            throw new ArgumentException("Read and accept the current Terms and acknowledge the Privacy Policy before continuing.");
    }
}

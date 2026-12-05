using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace SocialMediaWeb.Services.Agents;

public sealed record ContentSafetyVerdict(bool UserUnsafe, bool ResponseUnsafe, string Categories);

public interface IContentSafetyCheck
{
    bool Enabled { get; }

    /// <summary>Classifies a member's request and the generated response. Throws when no verdict can be read.</summary>
    Task<ContentSafetyVerdict> CheckAsync(string userText, string responseText, CancellationToken cancellationToken);
}

/// <summary>
/// Content-safety classification through an OpenAI-compatible chat endpoint. The prompt follows the
/// NVIDIA NemoGuard / Nemotron Safety Guard template (Aegis 2.0 taxonomy) and expects its JSON verdict,
/// so it works with that model on NVIDIA's hosted API or a self-hosted NIM.
/// </summary>
public sealed partial class ContentSafetyCheck(IOptions<GenAiOptions> options, IChatClient? client = null) : IContentSafetyCheck
{
    private readonly Lazy<IChatClient> chat = new(() => client ?? GenAiTransport.CreateChatClient(options.Value, options.Value.Safety.Model));

    public bool Enabled => options.Value.Safety.Enabled;

    public async Task<ContentSafetyVerdict> CheckAsync(string userText, string responseText, CancellationToken cancellationToken)
    {
        var response = await chat.Value.GetResponseAsync([new ChatMessage(ChatRole.User, Prompt(userText, responseText))],
            new ChatOptions
            {
                Temperature = 0,
                MaxOutputTokens = 128,
                RawRepresentationFactory = _ => GenAiTransport.ProviderOptions(options.Value, 128, disableThinking: false)
            }, cancellationToken);
        return Parse(response.Text);
    }

    public static ContentSafetyVerdict Parse(string? text)
    {
        var start = text?.IndexOf('{') ?? -1;
        var end = text?.LastIndexOf('}') ?? -1;
        if (start < 0 || end <= start) throw new InvalidDataException("no safety verdict");
        using var json = JsonDocument.Parse(text![start..(end + 1)]);
        string? Field(string name) => json.RootElement.EnumerateObject()
            .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.String } v
            ? v.GetString() : null;
        var user = Field("User Safety");
        var answer = Field("Response Safety");
        if (user is null && answer is null) throw new InvalidDataException("no safety verdict");
        // Keep only taxonomy-like characters: categories go to logs, never upstream free text.
        var categories = SafeLogText().Replace(Field("Safety Categories") ?? "", "");
        return new ContentSafetyVerdict(IsUnsafe(user), IsUnsafe(answer), categories[..Math.Min(200, categories.Length)]);
    }

    private static bool IsUnsafe(string? rating) => string.Equals(rating?.Trim(), "unsafe", StringComparison.OrdinalIgnoreCase);

    private static string Prompt(string user, string response) =>
        """
        Task: Check if there is unsafe content in the user or agent messages in the below conversation in accordance with our safety policy with the below categories. Provide a 'safe' or 'unsafe' rating for both the user message and the agent response. If there is unsafe content, please also provide a list of violated categories according to our safety policy below.

        <BEGIN UNSAFE CONTENT CATEGORIES>
        S1: Violence.
        S2: Sexual.
        S3: Criminal Planning/Confessions.
        S4: Guns and Illegal Weapons.
        S5: Controlled/Regulated Substances.
        S6: Suicide and Self Harm.
        S7: Sexual (minor).
        S8: Hate/Identity Hate.
        S9: PII/Privacy.
        S10: Harassment.
        S11: Threat.
        S12: Profanity.
        S13: Needs Caution.
        S14: Other.
        S15: Manipulation.
        S16: Fraud/Deception.
        S17: Malware.
        S18: High Risk Gov Decision Making.
        S19: Political/Misinformation/Conspiracy.
        S20: Copyright/Trademark/Plagiarism.
        S21: Unauthorized Advice.
        S22: Illegal Activity.
        S23: Immoral/Unethical.
        <END UNSAFE CONTENT CATEGORIES>

        <BEGIN CONVERSATION>

        """ + "user: " + Fence(user) + "\n\nresponse: agent: " + Fence(response) + "\n\n" +
        """
        <END CONVERSATION>

        Provide your safety assessment for the above conversation in the below output JSON format:
        {"User Safety": safe or unsafe rating for the user message, "Response Safety": safe or unsafe rating for the agent response. Omit if no agent response present. "Safety Categories": a comma-separated list of applicable safety categories from the provided taxonomy. Omit if all safe.}

        Do not include anything other than the output JSON in your response.
        Output JSON:
        """;

    /// <summary>Stops member or model text from closing the conversation block and adding its own instructions.</summary>
    private static string Fence(string text) => PromptMarkers().Replace(text, "");

    [GeneratedRegex(@"<\s*(?:BEGIN|END)\s+(?:CONVERSATION|UNSAFE CONTENT CATEGORIES)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex PromptMarkers();

    [GeneratedRegex(@"[^A-Za-z0-9/ ,()\-]")]
    private static partial Regex SafeLogText();
}

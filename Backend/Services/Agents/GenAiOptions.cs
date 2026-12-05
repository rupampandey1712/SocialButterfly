namespace SocialMediaWeb.Services.Agents;

public sealed class GenAiOptions
{
    public string BaseUrl { get; set; } = "https://integrate.api.nvidia.com/v1";
    public string Model { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 90;
    public int MaxOutputTokens { get; set; } = 1000;
    public bool UseLegacyMaxTokens { get; set; } = true;

    /// <summary>
    /// Turns off hidden reasoning for "thinking" models (for example NVIDIA Nemotron) by sending
    /// <c>chat_template_kwargs.enable_thinking = false</c>. Without it such models can spend the whole
    /// output budget on reasoning and return an empty, truncated answer.
    /// </summary>
    public bool DisableThinking { get; set; }

    /// <summary>Content-safety classification of writing-assistant input and output.</summary>
    public GenAiSafetyOptions Safety { get; set; } = new();

    /// <summary>Daily caps on paid model calls.</summary>
    public GenAiQuotaOptions Quota { get; set; } = new();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey)
        && !string.IsNullOrWhiteSpace(Model)
        && TimeoutSeconds is >= 5 and <= 180
        && MaxOutputTokens is >= 128 and <= 2048
        && Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
        // A deployment that requires safety checks must not generate without them.
        && (!Safety.Required || Safety.Enabled);
}

public sealed class GenAiSafetyOptions
{
    /// <summary>
    /// Safety classifier served by the same provider and key, for example
    /// <c>nvidia/llama-3.1-nemoguard-8b-content-safety</c>. Empty turns the check off.
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>When true, generation is unavailable unless <see cref="Model"/> is set.</summary>
    public bool Required { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(Model);
}

public sealed class GenAiQuotaOptions
{
    /// <summary>Model calls one member may trigger per UTC day. 0 = unlimited.</summary>
    public int DailyCallsPerUser { get; set; } = 100;

    /// <summary>Model calls all members together may trigger per UTC day (a spending cap). 0 = unlimited.</summary>
    public int DailyCallsTotal { get; set; }
}

public sealed class GenAiUnavailableException : Exception
{
    public GenAiUnavailableException() : base("Text generation is unavailable. Please try again later.") { }
}

/// <summary>
/// Generated or submitted content failed a safety or output check. <see cref="Exception.Message"/> is
/// safe to show the member; <see cref="Reason"/> is our own text for logs and never contains content.
/// </summary>
public sealed class GenAiContentRejectedException(string stage, string userMessage, string reason) : Exception(userMessage)
{
    public string Stage { get; } = stage;
    public string Reason { get; } = reason;
}

public sealed class GenAiQuotaExceededException(string message, int retryAfterSeconds) : Exception(message)
{
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}

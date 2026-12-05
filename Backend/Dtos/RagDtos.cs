using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Dtos;

public sealed class RagAskRequest
{
    [Required, StringLength(1000, MinimumLength = 3)]
    public string Question { get; set; } = "";
    [RegularExpression("^(all|following)$")]
    public string Scope { get; set; } = "all";
}
public sealed record RagSource(string Id, int PostId, int? CommentId, string Author, string Excerpt, string Url);
public sealed record RagAnswer(string Answer, IReadOnlyList<RagSource> Sources, bool Found, DateTime GeneratedAt,
    long CorpusVersion, bool Cached = false, bool RetrievalCached = false);
public sealed record RagStatus(bool Configured, bool Available, bool CacheAvailable);

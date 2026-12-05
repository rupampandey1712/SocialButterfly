namespace SocialMediaWeb.Dtos;

public sealed class AttachmentDto
{
    public Guid Id { get; set; }
    public string Url => $"/api/Media/{Id}";
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
}

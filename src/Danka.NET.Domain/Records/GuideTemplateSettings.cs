namespace Danka.NET.Domain.Records;

public sealed class GuideTemplateSettings : Entity
{
    public int Singleton { get; set; } = 1;
    public string TemplateId { get; set; } = "visitor-guide";
    public int TemplateVersion { get; set; } = 1;
    public string PageProfile { get; set; } = "A4-landscape";
    public string FixedLabelProfile { get; set; } = "ja-v1";
}

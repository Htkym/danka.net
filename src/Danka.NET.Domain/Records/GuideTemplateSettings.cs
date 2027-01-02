namespace Danka.NET.Domain.Records;

public sealed class GuideTemplateSettings : Entity
{
    public static IReadOnlyDictionary<string, string> Profiles { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["visitor-guide"] = "A4-landscape",
        ["internal-map"] = "A4-landscape",
        ["memorial-list"] = "A4-landscape",
        ["death-register"] = "A4-landscape",
        ["death-register-vertical"] = "A4-portrait",
        ["address-label"] = "postcard-portrait",
        ["day-schedule"] = "A4-portrait",
        ["family-tree"] = "A4-landscape",
        ["table-export"] = "dynamic"
    }.AsReadOnly();

    public static GuideTemplateSettings[] CreateDefaults() => Profiles.Select(profile => new GuideTemplateSettings
    {
        Id = Guid.NewGuid(), TemplateId = profile.Key, PageProfile = profile.Value
    }).ToArray();

    public int Singleton { get; set; } = 1;
    public string TemplateId { get; set; } = "visitor-guide";
    public int TemplateVersion { get; set; } = 1;
    public string PageProfile { get; set; } = "A4-landscape";
    public string FixedLabelProfile { get; set; } = "ja-v1";
}

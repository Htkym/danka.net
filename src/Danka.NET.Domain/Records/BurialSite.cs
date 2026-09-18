namespace Danka.NET.Domain.Records;

public sealed class BurialSite : Entity
{
    public string NameRaw { get; set; } = "";
    public BurialSiteKind Kind { get; set; }
    public string? NoteRaw { get; set; }
}

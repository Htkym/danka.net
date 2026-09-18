namespace Danka.NET.Domain.Records;

public sealed class MapDocument : Entity
{
    public Guid BurialSiteId { get; set; }
    public string InternalNameRaw { get; set; } = "";
    public Guid? PublishedRevisionId { get; set; }
    public MapDocumentStatus Status { get; set; }
}

namespace Danka.NET.Application.Ledger;

public sealed record RelatedPersonInput(Guid Id, Guid RelatedPersonId, string? RelationshipRaw = null, string? RoleLabelRaw = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(RelatedPersonInput);
}

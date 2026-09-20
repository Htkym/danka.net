using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record BurialSiteInput(string NameRaw, BurialSiteKind Kind, string? NoteRaw = null)
{
    public override string ToString() => nameof(BurialSiteInput);
}

using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Ledger;

public sealed record PersonInput(string NameRaw, string? ReadingRaw = null, string? PostalCodeRaw = null,
    string? AddressRaw = null, string? PhoneRaw = null, HistoricalDate? BirthDate = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(PersonInput);
}

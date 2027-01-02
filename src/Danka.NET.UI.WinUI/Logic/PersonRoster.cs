using System.Globalization;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Text;

namespace Danka.NET.UI.WinUI;

internal enum PersonPurpose { Subject, Related, Successor }

internal sealed class PersonRoster
{
    private static readonly StringComparer Japanese = StringComparer.Create(CultureInfo.GetCultureInfo("ja-JP"), true);
    private readonly (PersonListRow Person, string Key)[] entries;
    public PersonPurpose Purpose { get; }

    public PersonRoster(IEnumerable<PersonListRow> people, PersonPurpose purpose, IReadOnlySet<Guid>? excluded = null,
        IReadOnlySet<Guid>? members = null)
    {
        Purpose = purpose;
        entries = people.Where(person => !person.IsDeleted && excluded?.Contains(person.Id) != true &&
                (purpose != PersonPurpose.Successor || !person.IsDeceased))
            .OrderByDescending(person => members?.Contains(person.Id) == true)
            .ThenBy(person => person.ReadingRaw ?? person.NameRaw, Japanese)
            .Select(person => (person, SearchText.Normalize(string.Join('|', person.NameRaw, person.ReadingRaw,
                person.Aliases, person.AliasReadings, person.PhoneRaw, person.Households, person.BirthDateRaw,
                person.DharmaNameRaw, person.DharmaReadingRaw))))
            .ToArray();
    }

    public PersonListRow[] Filter(string search)
    {
        var key = SearchText.Normalize(search);
        return entries.Where(entry => entry.Key.Contains(key, StringComparison.Ordinal)).Select(entry => entry.Person).ToArray();
    }
}

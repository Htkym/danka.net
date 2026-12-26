using Danka.NET.Application.Burial;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Benchmarks;

internal sealed class ReadQueries(LocalWorkspaceManager manager, AuthenticationSession session)
{
    private readonly BurialService burial = new(manager, session);
    private readonly DeceasedService deceased = new(manager, session);
    private readonly HouseholdService households = new(manager, session);
    private readonly PersonService people = new(manager, session);

    public async Task<(Guid[] Ids, int Holders)> BurialsAsync(string search)
    {
        var spaces = new List<BurialSpaceDetails>();
        for (var skip = 0; ; skip += 100)
        {
            var page = await burial.SearchAsync(Temple.Site, search: search, skip: skip);
            spaces.AddRange(page);
            if (page.Count < 100) break;
        }
        var names = new Dictionary<Guid, string>();
        foreach (var right in spaces.SelectMany(row => row.Rights).Where(row => row.Status == CurrentRecordStatus.Current))
        {
            if (right.Input.HouseholdId is { } home && !names.ContainsKey(home))
                names[home] = (await households.GetAsync(home))?.Input.DisplayNameRaw ?? throw new InvalidDataException("Missing household");
            if (right.Input.HolderPersonId is { } holder && !names.ContainsKey(holder))
                names[holder] = (await people.GetAsync(holder))?.Input.NameRaw ?? throw new InvalidDataException("Missing holder");
        }
        return (spaces.Select(row => row.Id).ToArray(), names.Count / 2);
    }

    public async Task<Guid[]> DeathsAsync()
    {
        var rows = new List<DeceasedDetails>();
        for (var skip = 0; ; skip += 100)
        {
            var page = await deceased.SearchAsync(skip: skip);
            rows.AddRange(page);
            if (page.Count < 100) break;
        }
        return rows.Select(row => row.Id).ToArray();
    }
}

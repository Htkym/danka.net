using Danka.NET.Application.Burial;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Benchmarks;

internal sealed class ReadQueries(LocalWorkspaceManager manager, AuthenticationSession session)
{
    private readonly BurialService burial = new(manager, session);
    private readonly DeceasedService deceased = new(manager, session);

    public async Task<(Guid[] Ids, int Holders)> BurialsAsync(string search)
    {
        var spaces = search.Length == 0 ? (await burial.CatalogAsync()).Spaces : await burial.ListAsync(Temple.Site, search: search);
        return (spaces.Select(row => row.Id).ToArray(), spaces.Count(row => !string.IsNullOrEmpty(row.CurrentHolders)));
    }

    public async Task<Guid[]> DeathsAsync() => (await deceased.ListAsync()).Select(row => row.Id).ToArray();
}

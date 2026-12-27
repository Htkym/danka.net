using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Text;
using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record DirectoryMatches(IReadOnlyList<HouseholdListRow> Households, IReadOnlyList<PersonListRow> People,
    IReadOnlyList<DeceasedListRow> Deceased, IReadOnlyList<BurialSpaceListRow> Spaces);

public sealed record SearchDirectory(string Text) : IQuery<DirectoryMatches>
{
    public override string ToString() => nameof(SearchDirectory);
}

[Handler]
public sealed class SearchDirectoryHandler(IWorkspaceTransactionFactory transactions, AuthenticationSession session) :
    IQueryHandler<SearchDirectory, DirectoryMatches>
{
    private const int Limit = 6;
    private readonly WorkspaceExecutor executor = new(transactions, session, TimeProvider.System);

    public ValueTask<DirectoryMatches> HandleAsync(SearchDirectory request, CancellationToken cancellationToken)
    {
        InputValidation.Text(request.Text, "検索語", 1024);
        var key = SearchText.Normalize(request.Text);
        return executor.ReadAsync<DirectoryMatches>(Permission.Read, async (transaction, token) =>
        {
            if (key.Length == 0) return new([], [], [], []);
            return new(
                await transaction.Households.ListHouseholdAsync(key, null, null, false, Limit, token).ConfigureAwait(false),
                await transaction.People.ListPersonAsync(key, null, false, Limit, token).ConfigureAwait(false),
                await transaction.People.ListDeceasedAsync(key, null, false, Limit, token).ConfigureAwait(false),
                await transaction.Burials.ListBurialSpaceAsync(null, null, key, false, null, Limit, token).ConfigureAwait(false));
        }, cancellationToken);
    }
}

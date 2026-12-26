using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Text;
using Zendiator;

namespace Danka.NET.Application.Memorial;

public sealed record PrepareMemorialSheet(int TargetYear, Guid RuleSetId) : IQuery<MemorialSheet>;

[Handler]
public sealed class PrepareMemorialSheetHandler(MemorialService service) : IQueryHandler<PrepareMemorialSheet, MemorialSheet>
{
    public ValueTask<MemorialSheet> HandleAsync(PrepareMemorialSheet request, CancellationToken cancellationToken) =>
        service.PrepareAsync(request.TargetYear, request.RuleSetId, cancellationToken);
}

public enum MemorialReview { All, Check, Unresolved, Confirmed }

public sealed record MemorialFilter(string Search = "", MemorialReview Review = MemorialReview.All, Guid? DistrictId = null);

public sealed record MemorialRow(Guid Id, Guid? Item, string Name, string? Dharma, string Label, string Due,
    string Calculation, string Reasons, HistoricalDate Death, IReadOnlyList<MemorialAddress> Households)
{
    public string Key => $"{Id:N}-{Item:N}";
    public string Families => string.Join("・", Households.Select(h => h.HouseholdName));
    public MemorialReview State => Item is null ? MemorialReview.Unresolved :
        Reasons.Length == 0 ? MemorialReview.Confirmed : MemorialReview.Check;
    public bool CanMail => State == MemorialReview.Confirmed && Households is [{ CanMail: true }];
    public override string ToString() => nameof(MemorialRow);
}

public sealed class MemorialSheet
{
    public MemorialCandidateBatch Batch { get; }
    public IReadOnlyList<MemorialRow> Rows { get; }
    internal Guid DatasetId { get; }

    private MemorialSheet(Guid datasetId, MemorialCandidateBatch batch, List<MemorialRow> rows) =>
        (DatasetId, Batch, Rows) = (datasetId, batch, rows.AsReadOnly());

    public IReadOnlyList<MemorialRow> Select(MemorialFilter filter, bool mailing = false)
    {
        var key = SearchText.Normalize(filter.Search);
        return Rows.Where(row => (!mailing || row.CanMail) &&
            (filter.Review == MemorialReview.All || row.State == filter.Review) &&
            (!filter.DistrictId.HasValue || row.Households.Any(h => h.DistrictId == filter.DistrictId)) &&
            (key.Length == 0 || SearchText.Normalize($"{row.Name}\n{row.Dharma}\n{row.Families}\n{row.Label}").Contains(key))).ToArray();
    }

    internal static async ValueTask<MemorialSheet> ReadAsync(IReadOnlyWorkspaceTransaction read, int year, Guid rule,
        DateTimeOffset now, CancellationToken token)
    {
        var (batch, inputs) = await MemorialService.CalculateCoreAsync(read, year, rule, now, token).ConfigureAwait(false);
        var people = inputs.ToDictionary(i => i.DeceasedRecordId);
        var ids = inputs.SelectMany(i => i.Households).Select(h => h.Id).Distinct().ToArray();
        var addresses = await read.Memorials.ReadAddressesAsync(ids, token).ConfigureAwait(false);
        var rows = new List<MemorialRow>(batch.Candidates.Count + batch.UnresolvedRecords.Count);
        foreach (var c in batch.Candidates)
            Add(c.DeceasedRecordId, c.RuleItemId, c.MemorialLabel, c.TheoreticalDate?.ToString("yyyy/MM/dd") ?? "未定",
                $"{c.DeathYear}年 ＋ {c.YearOffset}年", c.ReviewReasons);
        foreach (var unresolved in batch.UnresolvedRecords)
            Add(unresolved.DeceasedRecordId, null, "", "未定", people[unresolved.DeceasedRecordId].DeathDate.RawText ?? "", unresolved.Reasons);
        return new(read.DatasetId, batch, rows);

        void Add(Guid id, Guid? item, string label, string due, string calculation, IReadOnlyList<string> reasons)
        {
            var person = people[id];
            var homes = person.Households.DistinctBy(h => h.Id).OrderBy(h => h.Id).Select(h =>
                addresses.GetValueOrDefault(h.Id) ?? new MemorialAddress(h.Id, h.DisplayName, null, null, null, null, null, null, null)).ToList();
            rows.Add(new(id, item, person.SecularName, person.DharmaName, label, due, calculation,
                MemorialText.ReviewReasons(reasons), person.DeathDate, homes.AsReadOnly()));
        }
    }
}

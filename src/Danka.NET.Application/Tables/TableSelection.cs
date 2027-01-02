using System.Globalization;
using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;
using static Danka.NET.Domain.Dates.JapaneseDateFormatter;

namespace Danka.NET.Application.Tables;

internal static class TableSelection
{
    private static readonly StringComparer Japanese = StringComparer.Create(CultureInfo.GetCultureInfo("ja-JP"), true);

    internal static async ValueTask<TablePdf> ReadAsync(IReadOnlyWorkspaceTransaction read, GetTableRows request,
        TimeProvider clock, CancellationToken token)
    {
        var (definition, year, excludedIds) = request;
        var (_, selection, layout, page) = definition;
        var kanji = page.NumberStyle == NumberStyle.Kanji;
        var excluded = excludedIds?.ToHashSet();
        var order = (selection.SavedTargetIds ?? []).Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index);
        var groups = new Dictionary<Heading, List<Entry>>();
        var anniversaries = new Dictionary<Guid, Heading>();
        ILookup<Guid, MemorialCandidate>? candidates = null;
        var ids = selection.Mode == TableSelectionMode.ManualSelection ? order.Keys.ToArray() : null;

        if (selection.Mode == TableSelectionMode.MemorialYearRule)
        {
            var rules = await read.Memorials.ListAsync(token).ConfigureAwait(false);
            var rule = rules.FirstOrDefault(r => r.Status == RuleSetStatus.Confirmed &&
                year >= r.EffectiveFromTargetYear && year <= (r.EffectiveToTargetYear ?? 9999))
                ?? throw new UseCaseException("RULE_NOT_FOUND", "この年の年忌の設定を確認してください。");
            var items = await read.Memorials.ItemsAsync(rule.Id, token).ConfigureAwait(false);
            foreach (var item in items.Where(i => i.IsEnabled))
            {
                var number = MemorialYearMath.AnniversaryNumber(item.YearOffset, item.Label);
                var deathYear = MemorialYearMath.TargetDeathYear(year, item.YearOffset);
                if (deathYear < 1 || selection.IncludedAnniversaryNumbers?.Contains(number) == false) continue;
                var label = !kanji && item.Label == MemorialYearMath.DefaultLabel(number)
                    ? number == 1 ? "1周忌" : $"{number}回忌" : item.Label;
                var heading = new Heading(number, label, FormatEraYear(deathYear, kanji), item.Id);
                anniversaries.Add(item.Id, heading);
                if (selection.GroupBy == TableGroupBy.MemorialYear && !layout.SkipEmptyGroups)
                    groups.Add(heading, []);
            }
            var (batch, _) = await MemorialService.CalculateCoreAsync(read, year, rule.Id, clock.GetUtcNow(), token)
                .ConfigureAwait(false);
            candidates = batch.Candidates.Where(c => anniversaries.ContainsKey(c.RuleItemId) &&
                (selection.IncludeUnconfirmedDates || !c.ReviewReasons.Contains("DeathDateNotConfirmed")))
                .ToLookup(c => c.DeceasedRecordId);
            ids = candidates.Select(group => group.Key).ToArray();
        }

        var subjects = await read.Tables.SubjectsAsync(definition, ids, token).ConfigureAwait(false);
        foreach (var subject in subjects)
        {
            token.ThrowIfCancellationRequested();
            if (excluded?.Contains(subject.Id) == true) continue;
            if (candidates is null) Add(subject, null);
            else foreach (var candidate in candidates[subject.Id]) Add(subject, anniversaries[candidate.RuleItemId]);
        }

        void Add(TableSubject subject, Heading? anniversary)
        {
            var homes = subject.Homes;
            if (selection.GroupBy is TableGroupBy.Household or TableGroupBy.District or TableGroupBy.Category && homes.Count > 0)
            {
                foreach (var grouping in homes.GroupBy(HomeHeading))
                    Group(grouping.Key, subject with { Homes = grouping.ToArray() }, anniversary);
                return;
            }
            var heading = selection.GroupBy switch
            {
                TableGroupBy.MemorialYear => anniversary!,
                TableGroupBy.DeathMonth when subject.DeathDate?.Month is { } month =>
                    new Heading(month, Number(month, kanji) + "月"),
                TableGroupBy.DeathMonth => new Heading(13, "月日不詳"),
                TableGroupBy.None => new Heading(0, ""),
                _ => new Heading(1, "未設定")
            };
            Group(heading, subject, anniversary);
        }

        Heading HomeHeading(TableHousehold home) => selection.GroupBy switch
        {
            TableGroupBy.District when home.District is { } district => new(0, district),
            TableGroupBy.Category when home.Category is { } category => new(0, category),
            TableGroupBy.Household => new(0, home.Name, Id: home.Id),
            _ => new(1, "未設定")
        };

        void Group(Heading heading, TableSubject subject, Heading? anniversary)
        {
            if (!groups.TryGetValue(heading, out var entries)) groups[heading] = entries = [];
            entries.Add(new(subject, anniversary?.Title));
        }

        var ordered = groups.OrderBy(pair => pair.Key.Sort).ThenBy(pair => pair.Key.Title, Japanese).ThenBy(pair => pair.Key.Id);
        var arranged = selection.GroupOrder == GroupOrder.Descending ? ordered.Reverse() : ordered;
        var result = arranged.Select(group => new TableGroup(group.Key.Title, group.Key.Subtitle,
            Sort(group.Value, selection.RowSortOrder, order).Select(item => new TableRow(item.Subject.Id,
                item.Subject.Name, layout.Slots.Select(s => Cell(item, s.FieldKind, kanji)).ToArray())
                { Reading = item.Subject.Reading }).ToArray())).ToArray();
        var title = layout.TitleTemplate.Replace("{和暦年}", FormatEraYear(year, kanji)).Replace("{西暦年}", $"{Number(year, kanji)}年")
            .Replace("{出力日}", clock.GetLocalNow().ToString("yyyy年M月d日", CultureInfo.InvariantCulture))
            .Replace("{寺院名}", read.Directory.Metadata.TempleNameRaw);
        var headers = layout.Slots.Select(s => s.CustomHeader ?? TableTemplates.Header(s.FieldKind)).ToArray();
        return new(title, definition, headers, result, read.ContentChangeSequence);
    }

    private static IEnumerable<Entry> Sort(IEnumerable<Entry> entries, RowSortOrder sort, Dictionary<Guid, int> order)
    {
        var rows = sort switch
        {
            RowSortOrder.DeathMonthDayAsc => entries.OrderBy(e => e.Date?.Month ?? 13).ThenBy(e => e.Date?.Day ?? 32),
            RowSortOrder.DeathDateAsc => entries.OrderBy(e => e.Date?.GregorianYear ?? 10000)
                .ThenBy(e => e.Date?.Month ?? 13).ThenBy(e => e.Date?.Day ?? 32),
            RowSortOrder.DeathDateDesc => entries.OrderByDescending(e => e.Date?.GregorianYear)
                .ThenByDescending(e => e.Date?.Month).ThenByDescending(e => e.Date?.Day),
            RowSortOrder.HouseholdNameAsc => entries.OrderBy(e => e.Subject.Homes.FirstOrDefault()?.Name, Japanese),
            RowSortOrder.ManualOrder => entries.OrderBy(e => order[e.Subject.Id]),
            _ => entries.OrderBy(e => e.Subject.Reading ?? e.Subject.Name, Japanese)
        };
        return rows.ThenBy(e => e.Subject.Name, Japanese).ThenBy(e => e.Subject.Id);
    }

    private static string Cell(Entry entry, TableFieldKind field, bool kanji)
    {
        var (p, anniversary) = entry;
        string Home(Func<TableHousehold, string?> read) => string.Join("・", p.Homes.Select(read)
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
        return field switch
        {
            TableFieldKind.DharmaName or TableFieldKind.LivingDharmaName => p.DharmaName ?? "",
            TableFieldKind.DharmaOrSecularName => string.IsNullOrWhiteSpace(p.DharmaName) ? p.Name : p.DharmaName,
            TableFieldKind.SecularName or TableFieldKind.PersonName => p.Name,
            TableFieldKind.SecularOrRepresentativeName => string.IsNullOrWhiteSpace(p.Name) ? Home(h => h.Representative) : p.Name,
            TableFieldKind.RepresentativeOrSecularName => Home(h => h.Representative) is { Length: > 0 } name ? name : p.Name,
            TableFieldKind.DeathMonthDay when entry.Date is { } d => FormatMonthDay(d, kanji),
            TableFieldKind.DeathDateEra when entry.Date is { } d => FormatEraYear(d, kanji) +
                (d is { GregorianYear: < 1868, RawText: not null } ? "" : FormatMonthDay(d, kanji)),
            TableFieldKind.DeathDateRaw => entry.Date?.RawText ?? "",
            TableFieldKind.AgeAtDeath => p.RecordedAge ?? "",
            TableFieldKind.MemorialLabel => anniversary ?? "",
            TableFieldKind.HouseholdName => Home(h => h.Name),
            TableFieldKind.RepresentativeName => Home(h => h.Representative),
            TableFieldKind.DistrictName => Home(h => h.District),
            TableFieldKind.CategoryName => Home(h => h.Category),
            TableFieldKind.Address => p.Address ?? Home(h => h.Address),
            TableFieldKind.Phone => p.Phone ?? Home(h => h.Phone),
            TableFieldKind.BurialSpaceLabel => p.BurialSpaces ?? "",
            TableFieldKind.PersonReading => p.Reading ?? "",
            TableFieldKind.RepresentativeReading => Home(h => h.RepresentativeReading),
            TableFieldKind.MaintenanceFee => Home(h => h.Fee is { } fee ? Number(fee, kanji) + "円" : null),
            TableFieldKind.GraveStatus => Home(h => h.GraveStatus switch
                { GraveStatus.HasGrave => "あり", GraveStatus.NoGrave => "なし", _ => "未設定" }),
            TableFieldKind.BuddhaCount => Home(h => Number(h.BuddhaCount, kanji)),
            _ => ""
        };
    }

    private static string Number(int value, bool kanji) => !kanji ? value.ToString(CultureInfo.InvariantCulture) :
        value switch
        {
            0 => "〇",
            <= 9999 => ToKanjiNumber(value),
            _ => Number(value / 10000, true) + "万" + (value % 10000 == 0 ? "" : ToKanjiNumber(value % 10000))
        };

    private sealed record Heading(int Sort, string Title, string Subtitle = "", Guid? Id = null);
    private sealed record Entry(TableSubject Subject, string? Anniversary)
    {
        internal HistoricalDate? Date => Subject.DeathDate;
    }
}

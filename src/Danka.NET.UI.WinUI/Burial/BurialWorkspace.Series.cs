using Danka.NET.Application.Burial;
using Danka.NET.Domain.Records;
using static Danka.NET.UI.WinUI.BurialForm;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private BurialSeries? lastSeries;
    private Guid? lastScope;

    private void NewSeries()
    {
        if (catalog.Site is not { } site) return;
        Master(new Series(Guid.NewGuid(), site.Id, catalog.Scope ?? site.RootNodeId,
            site.Input.Kind == BurialSiteKind.Columbarium ? BurialSpaceKind.ColumbariumSlot : BurialSpaceKind.GravePlot));
    }

    private Element SeriesForm(Series series, bool enabled) => VStack(12,
        Choice("BurialSeriesScope", "番号を管理する階層", catalog.Tree.Nodes.Select(n => n.Id).ToArray(), series.Scope, catalog.Tree.Path,
            id => Edit(series, s => s with { Scope = id }), enabled),
        Choice("BurialSeriesKind", "区画の種別", Enum.GetValues<BurialSpaceKind>(), series.Kind, k => DisplayText.Of(k),
            kind => Edit(series, s => s with { Kind = kind }), enabled),
        Field("BurialSeriesPrefix", "接頭辞（例　東-A-）", series.Prefix, v => Edit(series, s => s with { Prefix = v }), enabled),
        Field("BurialSeriesFirst", "開始番号", series.First, v => Edit(series, s => s with { First = v }), enabled),
        Field("BurialSeriesDigits", "最小桁数", series.Digits, v => Edit(series, s => s with { Digits = v }), enabled),
        Field("BurialSeriesCount", "件数（必須）", series.Count, v => Edit(series, s => s with { Count = v }), enabled),
        Label(series.Preview),
        Check("BurialSeriesConfirmed", "全区画の所在を確認済み", series.Confirmed, v => Edit(series, s => s with { Confirmed = v }), enabled),
        series.Confirmed ? Field("BurialSeriesEvidence", "確認根拠（必須）", series.Evidence,
            v => Edit(series, s => s with { Evidence = v }), enabled) : null,
        Choice("BurialSeriesRestriction", "利用制限", Enum.GetValues<RestrictionStatus>(), series.Restriction, r => DisplayText.Of(r),
            v => Edit(series, s => s with { Restriction = v }), enabled));

    private string SeriesConfirmation(Series series) =>
        $"「{catalog.Site!.Input.NameRaw} › {catalog.Tree.Path(series.Scope)}」に {series.Preview} を登録します。\n" +
        $"使用状況は不明、所在は{(series.Confirmed ? "確認済み" : "未確認")}、利用制限は{DisplayText.Of(series.Restriction)}です。";
}

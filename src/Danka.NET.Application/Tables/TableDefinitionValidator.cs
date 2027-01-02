using Danka.NET.Application.Common;
using Danka.NET.Domain.Tables;
using ZenValidation;

namespace Danka.NET.Application.Tables;

[ZenValidator]
internal sealed partial class TableDefinitionValidator : Validator<TableTemplateDefinition>
{
    protected override void DefineRules(RuleBuilder<TableTemplateDefinition> rules)
    {
        rules.For(d => d.DataSource).Must(source => Enum.IsDefined(source));
        rules.For(d => d.Selection).Must((in TableTemplateDefinition d, TableSelectionSpec spec) => Selection(d.DataSource, spec));
        rules.For(d => d.Layout).Must((in TableTemplateDefinition d, TableLayoutSpec spec) => Layout(d.DataSource, spec));
        rules.For(d => d.Page).Must(Page);
    }

    private static bool Selection(TableDataSource source, TableSelectionSpec value) =>
        value is not null && Enum.IsDefined(value.Mode) && Enum.IsDefined(value.GroupBy) &&
        Enum.IsDefined(value.GroupOrder) && Enum.IsDefined(value.RowSortOrder) &&
        (value.Mode != TableSelectionMode.MemorialYearRule || source == TableDataSource.Deceased) &&
        (value.GroupBy != TableGroupBy.MemorialYear || value.Mode == TableSelectionMode.MemorialYearRule) &&
        (value.GroupBy != TableGroupBy.DeathMonth || source == TableDataSource.Deceased) &&
        (value.RowSortOrder != RowSortOrder.ManualOrder || value.Mode == TableSelectionMode.ManualSelection) &&
        (value.IncludedAnniversaryNumbers is not { } numbers ||
            numbers.Length <= 999 && numbers.All(n => n is >= 1 and <= 999) && numbers.Distinct().Count() == numbers.Length) &&
        (value.DeathMonthFilter is null || source == TableDataSource.Deceased && value.DeathMonthFilter is >= 1 and <= 12) &&
        (value.GraveStatusFilter is not { } status || Enum.IsDefined(status)) &&
        ValidIds(value.DistrictIds) && ValidIds(value.CategoryIds) && ValidIds(value.SavedTargetIds);

    internal static bool ValidIds(Guid[]? ids) => ids is null ||
        !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length;

    private static bool Layout(TableDataSource source, TableLayoutSpec value)
    {
        if (value is null || !Enum.IsDefined(value.WritingDirection) || !Enum.IsDefined(value.LayoutStyle) ||
            value.TitleTemplate is not { Length: <= 256 } || !Text(value.TitleTemplate) ||
            !(value.UpperBandRatio is >= 0.40 and <= 0.80) || value.Slots is not { Length: >= 1 and <= 12 } ||
            !value.Slots.All(s => s is not null && TableTemplates.Supports(source, s.FieldKind) &&
                Enum.IsDefined(s.Placement) && Enum.IsDefined(s.FontScale) && Text(s.CustomHeader) &&
                s.WidthWeight is > 0 and <= 100)) return false;
        if (value.LayoutStyle == TableLayoutStyle.StandardGrid)
            return value.Slots.All(s => s.Placement == TablePlacement.GridColumn);
        var placements = value.Slots.Select(s => s.Placement).ToHashSet();
        return value.WritingDirection == WritingDirection.Vertical && placements.Count == value.Slots.Length &&
            placements.Contains(TablePlacement.UpperBand) && !placements.Contains(TablePlacement.GridColumn);
    }

    private static bool Page(TablePageSpec page) => page is not null &&
        Enum.IsDefined(page.PaperSize) && Enum.IsDefined(page.Orientation) && Enum.IsDefined(page.PaginationMode) &&
        page.ColumnsPerPage is >= 4 and <= 16 && Enum.IsDefined(page.BorderStyle) && Text(page.FontFamilyName) &&
        Enum.IsDefined(page.FallbackFontStyle) && Enum.IsDefined(page.NumberStyle);

    private static bool Text(string? value) => value is null || value.Length <= 256 &&
        !value.Any(char.IsControl) && InputValidation.IsValidUtf8(value);
}

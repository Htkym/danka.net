using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Tables;

public enum TableDataSource { Deceased, Person, Household }
public enum TableSelectionMode { MemorialYearRule, RuleFilter, ManualSelection }
public enum TableGroupBy { None, MemorialYear, DeathMonth, District, Category, Household }
public enum GroupOrder { Descending, Ascending }
public enum RowSortOrder { DeathMonthDayAsc, DeathDateAsc, DeathDateDesc, KanaAsc, HouseholdNameAsc, ManualOrder }
public enum WritingDirection { Vertical, Horizontal }
public enum TableLayoutStyle { TwoBandVerticalColumns, StandardGrid }
public enum TablePlacement { UpperBand, LowerBandRight, LowerBandLeft, GridColumn }
public enum FontScale { Large, Medium, Small }
public enum TablePaperSize { A4, B4, A3, B5 }
public enum TableOrientation { Landscape, Portrait }
public enum PaginationMode { ContinuousWallScroll, RepeatHeaderPerPage }
public enum BorderStyle { DoubleRule, SingleRule, Minimal }
public enum FallbackFontStyle { Mincho, Brush, Gothic }
public enum NumberStyle { Kanji, Arabic }
public enum TableFieldKind
{
    DharmaName, DharmaOrSecularName, SecularName, SecularOrRepresentativeName, RepresentativeOrSecularName,
    DeathMonthDay, DeathDateEra, DeathDateRaw, AgeAtDeath, MemorialLabel, HouseholdName, RepresentativeName,
    DistrictName, CategoryName, Address, Phone, BurialSpaceLabel, BlankNote, PersonName, PersonReading,
    LivingDharmaName, RepresentativeReading, MaintenanceFee, GraveStatus, BuddhaCount
}

public sealed record TableTemplateDefinition(TableDataSource DataSource, TableSelectionSpec Selection,
    TableLayoutSpec Layout, TablePageSpec Page);

public sealed record TableSelectionSpec(TableSelectionMode Mode, int[]? IncludedAnniversaryNumbers = null,
    bool IncludeUnconfirmedDates = false, Guid[]? DistrictIds = null, Guid[]? CategoryIds = null,
    int? DeathMonthFilter = null, GraveStatus? GraveStatusFilter = null, TableGroupBy GroupBy = TableGroupBy.None,
    GroupOrder GroupOrder = GroupOrder.Ascending, RowSortOrder RowSortOrder = RowSortOrder.KanaAsc,
    Guid[]? SavedTargetIds = null);

public sealed record TableLayoutSpec(string TitleTemplate, TableSlotSpec[] Slots,
    WritingDirection WritingDirection = WritingDirection.Vertical, TableLayoutStyle LayoutStyle = TableLayoutStyle.StandardGrid,
    bool ShowTitleColumnOrHeader = true, bool ShowGroupHeader = true, bool SkipEmptyGroups = true, double UpperBandRatio = 0.66);

public sealed record TableSlotSpec(TableFieldKind FieldKind, TablePlacement Placement = TablePlacement.GridColumn,
    string? CustomHeader = null, FontScale FontScale = FontScale.Medium, bool Bold = false, double WidthWeight = 1);

public sealed record TablePageSpec(TablePaperSize PaperSize = TablePaperSize.A4, TableOrientation Orientation = TableOrientation.Landscape,
    PaginationMode PaginationMode = PaginationMode.ContinuousWallScroll, int ColumnsPerPage = 9, bool ShowPasteGuide = true,
    BorderStyle BorderStyle = BorderStyle.DoubleRule, string? FontFamilyName = null, FallbackFontStyle FallbackFontStyle = FallbackFontStyle.Mincho,
    bool BoldHeadings = true, NumberStyle NumberStyle = NumberStyle.Kanji);

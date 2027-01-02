using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;
using static Danka.NET.Domain.Tables.TableFieldKind;

namespace Danka.NET.Application.Tables;

public static class TableTemplates
{
    private static readonly (string Key, string Name)[] Defaults =
    [
        ("nenkaibyou", "年回表（縦書き・掲示用）"),
        ("manual-vertical", "自由人選の縦書き表"),
        ("monthly-memorial-vertical", "月別 祥月命日表（縦書き）"),
        ("household-horizontal", "世帯一覧表（横書き）")
    ];

    public static IEnumerable<TableExportTemplate> BuiltIns(DateTimeOffset now) =>
        Defaults.Select((item, index) => new TableExportTemplate
        {
            Id = Guid.NewGuid(), NameRaw = item.Name, BuiltInKey = item.Key, SortOrder = index,
            DefinitionJson = Serialize(Default(item.Key)), CreatedAtUtc = now, UpdatedAtUtc = now
        });

    public static TableTemplateDefinition Default(string builtInKey) => builtInKey switch
    {
        "nenkaibyou" => new(TableDataSource.Deceased,
            new(TableSelectionMode.MemorialYearRule, GroupBy: TableGroupBy.MemorialYear,
                GroupOrder: GroupOrder.Descending, RowSortOrder: RowSortOrder.DeathMonthDayAsc),
            new("{和暦年}　年回表",
                [new(DharmaOrSecularName, TablePlacement.UpperBand, FontScale: FontScale.Large),
                 new(DeathMonthDay, TablePlacement.LowerBandRight, FontScale: FontScale.Small),
                 new(SecularOrRepresentativeName, TablePlacement.LowerBandLeft)],
                LayoutStyle: TableLayoutStyle.TwoBandVerticalColumns), new()),
        "manual-vertical" => new(TableDataSource.Person,
            new(TableSelectionMode.ManualSelection, RowSortOrder: RowSortOrder.ManualOrder),
            new("読み上げ表", [new(PersonName), new(PersonReading), new(HouseholdName)]),
            new(PaginationMode: PaginationMode.RepeatHeaderPerPage, ShowPasteGuide: false)),
        "monthly-memorial-vertical" => new(TableDataSource.Deceased,
            new(TableSelectionMode.RuleFilter, GroupBy: TableGroupBy.DeathMonth, RowSortOrder: RowSortOrder.DeathMonthDayAsc),
            new("祥月命日表", [new(DeathMonthDay), new(DharmaOrSecularName), new(SecularName), new(HouseholdName)]),
            new(PaginationMode: PaginationMode.RepeatHeaderPerPage, ShowPasteGuide: false)),
        "household-horizontal" => new(TableDataSource.Household,
            new(TableSelectionMode.RuleFilter, GroupBy: TableGroupBy.District, RowSortOrder: RowSortOrder.HouseholdNameAsc),
            new("世帯一覧表", [new(HouseholdName), new(RepresentativeName), new(Address, WidthWeight: 2), new(Phone)],
                WritingDirection.Horizontal),
            new(PaginationMode: PaginationMode.RepeatHeaderPerPage, ShowPasteGuide: false,
                BorderStyle: BorderStyle.SingleRule, NumberStyle: NumberStyle.Arabic)),
        _ => throw Invalid()
    };

    public static TableFieldKind[] Fields(TableDataSource source) =>
        Enum.GetValues<TableFieldKind>().Where(field => Supports(source, field)).ToArray();

    internal static bool Supports(TableDataSource source, TableFieldKind field) => field switch
    {
        >= DharmaName and <= MemorialLabel or BurialSpaceLabel => source == TableDataSource.Deceased,
        PersonName or PersonReading or LivingDharmaName => source == TableDataSource.Person,
        RepresentativeReading or MaintenanceFee or TableFieldKind.GraveStatus or BuddhaCount => source != TableDataSource.Deceased,
        _ => Enum.IsDefined(field)
    };

    public static string Header(TableFieldKind field) => field switch
    {
        DharmaName => "戒名・法名", DharmaOrSecularName => "戒名・法名（なければ俗名）", SecularName => "俗名",
        SecularOrRepresentativeName => "俗名（なければ代表者）", RepresentativeOrSecularName => "代表者（なければ俗名）",
        DeathMonthDay => "命日", DeathDateEra => "没年月日（和暦）", DeathDateRaw => "没年月日（原記載）",
        AgeAtDeath => "享年・行年", MemorialLabel => "回忌名", HouseholdName => "世帯名", RepresentativeName => "代表者",
        DistrictName => "地区", CategoryName => "区分", Address => "住所", Phone => "電話番号", BurialSpaceLabel => "墓所・位牌位置",
        BlankNote => "記入欄", PersonName => "氏名", PersonReading => "読み", LivingDharmaName => "生前戒名・法名",
        RepresentativeReading => "代表者よみ", MaintenanceFee => "維持費", TableFieldKind.GraveStatus => "墓の有無",
        BuddhaCount => "仏数", _ => throw Invalid()
    };

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static TableTemplateDefinition Parse(string json)
    {
        if (string.IsNullOrEmpty(json) || !InputValidation.IsValidUtf8(json) || Encoding.UTF8.GetByteCount(json) > 65_536)
            throw Invalid();
        try
        {
            var value = JsonSerializer.Deserialize<TableTemplateDefinition>(json, Json) ?? throw Invalid();
            Validate(value);
            return value;
        }
        catch (JsonException) { throw Invalid(); }
    }

    internal static string Serialize(TableTemplateDefinition definition)
    {
        Validate(definition);
        var json = JsonSerializer.Serialize(definition, Json);
        if (Encoding.UTF8.GetByteCount(json) > 65_536)
            throw new UseCaseException("TABLE_TEMPLATE_TOO_LARGE", "表の設定が大きすぎます。保存する人数を減らしてください。");
        return json;
    }

    public static void Validate(TableTemplateDetails template)
    {
        if (template is null || template.Id == Guid.Empty || template.Revision < 0 ||
            template.BuiltInKey is { } key && !Defaults.Any(pair => pair.Key == key)) throw Invalid();
        InputValidation.Text(template.NameRaw, "表の名前", 128, required: true);
        InputValidation.Text(template.DescriptionRaw, "用途メモ", 512);
        _ = Serialize(template.Definition);
    }

    private static void Validate(TableTemplateDefinition definition)
    {
        if (definition is null || !TableDefinitionValidator.ValidateFirst(definition).IsValid) throw Invalid();
    }

    internal static UseCaseException Invalid() => new("TABLE_TEMPLATE_INVALID", "表の対象、項目、用紙の設定を確認してください。");
}

using System.Globalization;
using Danka.NET.Application.Common;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.UI.WinUI;

internal sealed record AuditRow(AuditEventDetails Event, string Actor)
{
    private static readonly JsonSerializerOptions Presentation = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public string LocalTime { get; } = Event.OccurredAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    public static AuditRow From(AuditEventDetails entry, IReadOnlyDictionary<Guid, AppUserDetails> users)
    {
        var actor = entry.ActorKind switch
        {
            ActorKind.System => "システム",
            ActorKind.Recovery => "復旧",
            _ when entry.ActorUserId is { } id && users.TryGetValue(id, out var user)
                => AuditFilter.Name(user),
            _ => entry.ActorUserId?.ToString() ?? "利用者不明"
        };
        return new(entry, actor);
    }

    public IReadOnlyList<AuditChange> Differences()
    {
        using var document = JsonDocument.Parse(Event.ChangesJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return [];
        if (root.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Object) root = changes;
        var previous = root.TryGetProperty("before", out var before);
        var next = root.TryGetProperty("after", out var after);
        if (!previous && !next) return [];
        var result = new List<AuditChange>();
        Compare(before, after, "");
        return result;

        void Compare(JsonElement left, JsonElement right, string field)
        {
            if (left.ValueKind != JsonValueKind.Undefined && right.ValueKind != JsonValueKind.Undefined &&
                JsonElement.DeepEquals(left, right)) return;
            if ((left.ValueKind == JsonValueKind.Object || right.ValueKind == JsonValueKind.Object) &&
                left.ValueKind is JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined &&
                right.ValueKind is JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined)
            {
                foreach (var name in Keys(left).Union(Keys(right)))
                {
                    var path = field.Length == 0 ? FieldName(name) : field + "・" + FieldName(name);
                    Compare(Value(left, name), Value(right, name), path);
                }
                return;
            }
            if (left.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined &&
                right.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return;
            result.Add(new(field.Length == 0 ? "記録" : field, Display(left), Display(right)));
        }

        static IEnumerable<string> Keys(JsonElement element) => element.ValueKind == JsonValueKind.Object
            ? element.EnumerateObject().Select(p => p.Name) : [];
        static JsonElement Value(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var value) ? value : default;
        static string Display(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => "—",
            JsonValueKind.True => "はい", JsonValueKind.False => "いいえ",
            _ => value.ToString()
        };
    }

    private static string FieldName(string name) => name switch
    {
        "DisplayNameRaw" or "DisplayName" => "表示名", "NameRaw" or "Name" => "氏名・名称", "ReadingRaw" => "読み",
        "SecularNameRaw" => "俗名", "SecularReadingRaw" => "俗名の読み", "DharmaNameRaw" => "法名",
        "DharmaReadingRaw" => "法名の読み", "HouseholdCode" => "世帯番号", "AddressRaw" => "住所",
        "PhoneRaw" => "電話番号", "PostalCodeRaw" => "郵便番号", "DistrictId" => "地区", "CategoryId" => "区分",
        "RepresentativePersonId" => "代表者", "PersonId" => "人物", "HouseholdId" => "世帯", "RelationshipRaw" => "続柄",
        "BirthDate" => "生年月日", "DeathDate" => "没年月日", "RawText" => "原記載", "GregorianYear" => "西暦年",
        "Month" => "月", "Day" => "日", "Precision" => "精度", "VerificationStatus" => "確認状態", "SourceCalendar" => "暦",
        "BasisNoteRaw" => "照合根拠", "GregorianBasis" => "換算方法", "VerifiedAtUtc" => "確認日時", "VerifiedByUserId" => "確認者",
        "RecordedAgeLabel" => "年齢の表記", "RecordedAgeText" => "記載年齢", "NoteRaw" => "備考",
        "LoginName" => "利用者名", "Role" => "役割", "Status" => "状態", "LockoutUntilUtc" => "ロックアウト期限",
        "Revision" => "更新番号", "CodeRaw" or "Code" => "番号", "LabelRaw" => "名称", "SortOrder" => "表示順",
        "UsageStatus" => "使用状況", "RestrictionStatus" => "制限", "Kind" => "種別", "IsActive" => "有効",
        "IsDeleted" => "削除済み", "IsEnabled" => "使用する", "BurialSpaceId" => "区画", "BurialSiteId" => "施設",
        "IntermentDate" => "納骨日", "KnownSince" => "使用開始日", "TempleNameRaw" => "寺院名",
        "IncludeDeathDay" => "命日を算入", "ObonMonth" => "初盆の月", "ObonDay" => "初盆の日",
        "ObonAfterFortyNine" => "四十九日後の初盆", "Policy" => "忌日設定", "Version" => "版",
        "ConfirmedAtUtc" => "確定日時", "Confirmation" => "確認根拠",
        "AutoLockMinutes" => "自動ロックまでの分数", "RetainedBackupCount" => "保持世代数",
        "BackupIntervalMinutes" => "バックアップ間隔（分）", "BackupDirectory" => "バックアップ先", _ => name
    };

    public string FormatChanges()
    {
        using var document = JsonDocument.Parse(Event.ChangesJson);
        return JsonSerializer.Serialize(document.RootElement, Presentation);
    }
}

internal sealed record AuditChange(string Field, string Before, string After);

internal sealed record AuditFilter(string Time = "", string Actor = "", string Entity = "", string Action = "",
    string From = "", string To = "")
{
    public static string Name(AppUserDetails user) => $"{user.DisplayName}（{user.LoginName}）";

    public AuditConditions Conditions(IEnumerable<AppUserDetails> users)
    {
        ActorKind? kind = Actor switch
        {
            "" => null, "復旧" => ActorKind.Recovery, "システム" => ActorKind.System, _ => ActorKind.User
        };
        Guid? id = kind == ActorKind.User ? users.Single(user => Name(user) == Actor).Id : null;
        return new(SearchText.Identity(Time).Replace('-', '/'), Date(From), Date(To), kind, id, Entity, Action);
    }

    private static DateOnly? Date(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateOnly.TryParseExact(SearchText.Identity(text).Replace('-', '/'), "yyyy/M/d", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)) return date;
        throw new UseCaseException("DATE_INVALID", "期間は年/月/日で入力してください。");
    }
}

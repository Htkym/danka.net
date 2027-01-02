using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Import;

internal sealed class CsvInspection(CsvDocument document, CsvReferences references)
{
    private readonly Dictionary<string, ImportHousehold> codes = references.Households.Where(h => h.Code is not null)
        .ToDictionary(h => h.Code!);
    private readonly HashSet<(string, string, string)> households = references.Households.Select(h =>
        HouseholdKey(h.Name, h.Address, h.Phone)).ToHashSet();
    private readonly HashSet<Guid> representatives = references.Households.Where(h => !h.Deleted && h.Representative.HasValue)
        .Select(h => h.Representative!.Value).ToHashSet();
    private readonly ILookup<(Guid?, string), ImportPerson> people = references.People.ToLookup(p =>
        (p.HouseholdId, SearchText.Normalize(p.Name)));
    private readonly HashSet<(Guid, string)> deaths = references.Deaths.Select(d =>
        (d.HouseholdId, SearchText.Normalize(d.SecularName))).ToHashSet();
    private readonly ILookup<(LookupKind, string), ImportLookup> lookups = references.Lookups
        .SelectMany(l => new[] { l.Code, l.Name }.Select(SearchText.Identity).Distinct().Select(key => (Lookup: l, Key: key)))
        .ToLookup(pair => (pair.Lookup.Kind, pair.Key), pair => pair.Lookup);
    private readonly ILookup<(Guid?, string), ImportLocation> locations = references.Locations.ToLookup(l =>
        (l.ParentId, SearchText.Identity(l.ParentId.HasValue ? l.Name : l.Site)));
    private readonly HashSet<ImportSpace> spaces = references.Spaces.ToHashSet();
    private readonly Dictionary<object, int> seen = [];
    private readonly List<Action<CsvWriter>> pending = [];
    private readonly List<List<string>> errors = [];
    private int index;

    internal ImmutableArray<CsvPreviewRow> Check(CancellationToken token)
    {
        for (index = 0; index < document.Rows.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var row = document.Rows[index];
            errors.Add([.. row.Errors]);
            if (row.Fields.Length != document.Headers.Length) continue;
            try
            {
                switch (document.Kind)
                {
                    case CsvImportKind.Household: CheckHousehold(); break;
                    case CsvImportKind.Person: CheckPerson(); break;
                    case CsvImportKind.Deceased: CheckDeceased(); break;
                    case CsvImportKind.BurialSpace: CheckSpace(); break;
                }
            }
            catch (UseCaseException error) { Error(error.Message); }
        }
        return [.. document.Rows.Select((row, i) => row with { Errors = [.. errors[i].Distinct()] })];
    }

    internal void Stage(CsvWriter writer, CancellationToken token)
    {
        if (pending.Count != document.Rows.Length || errors.Any(e => e.Count != 0))
            throw new UseCaseException("CSV_RECHECK", "台帳と取込内容を再検査してください。");
        foreach (var apply in pending)
        {
            token.ThrowIfCancellationRequested();
            apply(writer);
        }
    }

    private void Error(string message) => errors[index].Add(message);

    private void Unique(object key, string name)
    {
        if (seen.TryAdd(key, index)) return;
        var previous = seen[key];
        Error($"{name}が{document.Rows[previous].Line}行目と重複しています。");
        if (errors[previous].Count < 12)
            errors[previous].Add($"{name}が{document.Rows[index].Line}行目と重複しています。");
    }

    private string Value(string name) => document.Rows[index].Fields[document.Headers.IndexOf(name)];
    private string? Optional(string name) => Value(name) is { Length: > 0 } text ? text : null;
    private static (string, string, string) HouseholdKey(string name, string? address, string? phone) =>
        (SearchText.Normalize(name), SearchText.Normalize(address), SearchText.Normalize(phone));

    private Guid? Lookup(LookupKind kind, string field)
    {
        if (Optional(field) is not { } code) return null;
        var entries = lookups[(kind, SearchText.Identity(code))].ToArray();
        if (entries.Length == 1) return entries[0].Id;
        Error($"{field}に一致する有効な項目を一つに特定できません。");
        return null;
    }

    private Guid? Household()
    {
        if (Optional("世帯番号") is not { } code) return null;
        if (codes.TryGetValue(SearchText.Identity(code), out var home) && !home.Deleted) return home.Id;
        Error("世帯番号に一致する有効な世帯がありません。");
        return null;
    }

    private void CheckHousehold()
    {
        var number = Optional("世帯番号");
        if (string.IsNullOrWhiteSpace(number)) number = null;
        else
        {
            var code = SearchText.Identity(number);
            Unique(code, "世帯番号");
            if (codes.ContainsKey(code)) Error("世帯番号は登録済みです。削除済みの世帯も確認してください。");
        }
        var person = Optional("代表者氏名");
        var reading = Optional("代表者読み");
        if (person is null && reading is not null) Error("代表者読みには代表者氏名が必要です。");
        var status = Value("墓の有無").Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant() switch
        {
            "" or "未設定" => GraveStatus.Unknown,
            "あり" or "有" or "1" or "true" => GraveStatus.HasGrave,
            "なし" or "無" or "0" or "false" => GraveStatus.NoGrave,
            _ => throw new UseCaseException("CSV_GRAVE_STATUS", "墓の有無は「あり」「なし」「未設定」で入力してください。")
        };
        var input = new HouseholdInput(Value("世帯名"), Optional("郵便番号"), Optional("住所"), Optional("電話番号"),
            Lookup(LookupKind.District, "地区"), Lookup(LookupKind.HouseholdCategory, "区分"),
            NoteRaw: Optional("備考"), HouseholdCode: number, MaintenanceFeeYen: Amount("維持費", "円"),
            GraveStatus: status, BuddhaCountOverride: Amount("仏数", "体柱人"));
        var identity = HouseholdKey(input.DisplayNameRaw, input.AddressRaw, input.PhoneRaw);
        Unique(identity, "世帯名・住所・電話番号");
        if (households.Contains(identity)) Error("同じ世帯名・住所・電話番号の世帯が登録済みです。");
        HouseholdService.ValidateInput(input);
        var representative = person is null ? null : new PersonInput(person, reading);
        if (representative is not null) PersonService.ValidateInput(representative);
        pending.Add(writer => writer.AddHousehold(number is null ? input with { HouseholdCode = NextHouseholdCode() } : input, representative));
    }

    private string NextHouseholdCode()
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var code = HouseholdCodeGenerator.Generate();
            var key = SearchText.Identity(code);
            if (!codes.ContainsKey(key) && seen.TryAdd(key, -1)) return code;
        }
        throw HouseholdService.NumberUnavailable();
    }

    private int? Amount(string field, string suffixes)
    {
        var text = Value(field).Normalize(NormalizationForm.FormKC).Trim();
        if (text.Length == 0) return null;
        if (suffixes.Contains(text[^1])) text = text[..^1].TrimEnd();
        if (field == "維持費" && text.Contains(','))
        {
            var groups = text.Split(',');
            if (groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(group => group.Length == 3))
                text = string.Concat(groups);
        }
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return value;
        throw new UseCaseException("CSV_NUMBER", $"{field}は整数で入力してください。");
    }

    private void CheckPerson()
    {
        var home = Household();
        var name = Value("氏名");
        var identity = SearchText.Normalize(name);
        Unique((home, identity), "世帯と氏名");
        if (people.Contains((home, identity)) || people.Contains((null, identity)) || home.HasValue && deaths.Contains((home.Value, identity)))
            Error("同名の人物または故人が登録済みです。所属する世帯を確認してください。");
        var input = new PersonInput(name, Optional("読み"), Optional("郵便番号"), Optional("住所"), Optional("電話番号"),
            CsvDate.Parse(Optional("生年月日"), Optional("日付精度")), Optional("備考"));
        PersonService.ValidateInput(input);
        var relationship = Optional("続柄");
        var dharma = Optional("生前戒名・法名");
        var reading = Optional("戒名・法名読み");
        InputValidation.Text(relationship, "続柄", 512);
        InputValidation.Text(dharma, "生前戒名・法名", 4096, dharma is not null || reading is not null);
        InputValidation.Text(reading, "戒名・法名読み", 4096);
        if (home is { } id) pending.Add(writer => writer.AddPerson(id, input, relationship, dharma, reading));
    }

    private void CheckDeceased()
    {
        var home = Household();
        var name = Value("俗名");
        var identity = SearchText.Normalize(name);
        Unique((home, identity), "世帯と俗名");
        if (home.HasValue && deaths.Contains((home.Value, identity))) Error("同じ世帯と俗名の故人が登録済みです。");
        ImportPerson? existing = null;
        if (Optional("名簿氏名") is { } registered)
        {
            var matches = people[(home, SearchText.Normalize(registered))].ToArray();
            if (matches.Length != 1 || matches[0].Deleted || !home.HasValue) Error("世帯と名簿氏名から人物を一人に特定できません。");
            else
            {
                existing = matches[0];
                Unique(existing.Id, "名簿の人物");
                if (existing.Deceased) Error("この人物には過去帳の登録があります。");
                if (representatives.Contains(existing.Id)) Error("代表者を先に交代するか、名簿の逝去登録を使用してください。");
                if (existing.DharmaName is not null &&
                    (Optional("戒名・法名") is { } dharma && dharma != existing.DharmaName ||
                     Optional("戒名・法名読み") is { } reading && reading != existing.DharmaReading))
                    Error("名簿の生前戒名・法名と戒名・法名が異なります。戒名・法名を確認してください。");
            }
        }
        if (people[(home, identity)].Any(p => p.Id != existing?.Id) || people.Contains((null, identity)))
            Error("同名の人物が登録済みです。名簿にいる方を選ぶときは「名簿氏名」を入力してください。");
        var date = CsvDate.Parse(Optional("没年月日"), Optional("日付精度"));
        if (date is null) return;
        var relationship = Optional("続柄");
        InputValidation.Text(relationship, "続柄", 512);
        var input = new DeceasedInput(existing?.Id ?? Guid.Empty, name, date, Optional("読み"), Optional("年齢種別"),
            Optional("年齢"), Optional("備考"), Optional("戒名・法名"), Optional("戒名・法名読み"));
        DeceasedService.ValidateInput(input);
        if (home is { } id) pending.Add(writer => writer.AddDeceased(id, input, relationship, existing?.DharmaName is not null));
    }

    private ImportLocation? Location()
    {
        var roots = locations[(null, SearchText.Identity(Value("施設名")))].ToArray();
        if (roots.Length != 1) return null;
        var target = roots[0];
        if (Optional("階層") is not { } path) return target;
        foreach (var part in path.Split('/'))
        {
            var choices = locations[(target.Id, SearchText.Identity(part))].ToArray();
            if (choices.Length != 1 || choices[0].SiteId != target.SiteId) return null;
            target = choices[0];
        }
        return target;
    }

    private void CheckSpace()
    {
        var home = Household();
        var location = Location();
        if (location is null) Error("施設名と階層に一致する番号範囲を一つに特定できません。");
        var kind = Value("種別") switch
        {
            "墓所区画" or "墓地区画" or "墓所" => BurialSpaceKind.GravePlot,
            "納骨堂" or "納骨壇" => BurialSpaceKind.ColumbariumSlot,
            "位牌位置" => BurialSpaceKind.MemorialTabletSlot,
            "合葬区画" or "合祀" or "合葬" => BurialSpaceKind.CollectiveSpace,
            _ => (BurialSpaceKind?)null
        };
        if (!kind.HasValue) Error("種別は「墓所区画」「納骨壇」「合葬区画」「位牌位置」のいずれかを指定してください。");
        var usage = Value("使用状況") switch
        {
            "不明" => UsageStatus.Unknown, "空き" => UsageStatus.Vacant, "使用中" => UsageStatus.InUse,
            "整備中" => UsageStatus.UnderMaintenance, _ => (UsageStatus?)null
        };
        if (!usage.HasValue) Error("使用状況は「不明」「空き」「使用中」「整備中」のいずれかを指定してください。");
        if (home.HasValue && kind == BurialSpaceKind.MemorialTabletSlot) Error("位牌位置への割り当ては位牌の画面で行ってください。");
        if (home.HasValue && usage != UsageStatus.InUse) Error("世帯の使用権を登録する区画は「使用中」を指定してください。");
        var code = Value("区画番号");
        InputValidation.Text(code, "区画番号", 256, true);
        InputValidation.Text(Optional("備考"), "備考", 16384);
        if (location is null || kind is null || usage is null) return;
        var key = new ImportSpace(location.Id, SearchText.Identity(code));
        Unique(key, "同じ階層の区画番号");
        if (spaces.Contains(key)) Error("同じ階層に登録済みの区画番号です。ごみ箱も確認してください。");
        var input = new BurialSpaceInput(location.SiteId, location.Id, code, kind.Value, usage.Value, NoteRaw: Optional("備考"));
        pending.Add(writer => writer.AddSpace(input, home));
    }
}

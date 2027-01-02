using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

internal sealed record BurialTarget(Guid Id, long Revision, string Name, UsageStatus Usage, RestrictionStatus Restriction)
{
    public BurialPlacement Placement(DateInput date, Guid actor, string note) =>
        new(Id, Revision, date.ToDate(actor), string.IsNullOrWhiteSpace(note) ? null : note);
}

internal abstract record BurialForm(Guid Id, long Revision)
{
    public sealed record Site(Guid Id, long Revision, BurialSiteInput Input, bool CreateMap = false) : BurialForm(Id, Revision);
    public sealed record Node(Guid Id, long Revision, LocationInput Input, string Order) : BurialForm(Id, Revision)
    {
        public LocationInput Value => NumericInput.TryParse(Order, out int order) ? Input with { SortOrder = order }
            : throw new UseCaseException("VALIDATION_FAILED", "表示順は整数で指定してください。");
    }
    public sealed record Space(Guid Id, long Revision, BurialSpaceInput Input) : BurialForm(Id, Revision);
    public sealed record Tablet(Guid Id, long Revision, MemorialTabletInput Input) : BurialForm(Id, Revision);
    public sealed record Right(Guid Id, Guid? PriorId, long Revision, BurialRightInput Input, DateInput Date, bool Succession = false, string? Note = null) : BurialForm(Id, Revision);
    public sealed record Relinquish(Guid Id, Guid PriorId, long Revision, long SpaceRevision, UsageStatus After, DateInput Date) : BurialForm(Id, Revision);
    public sealed record Transfer(Guid Id, Guid PriorId, long Revision, Guid DeceasedId, EntryKind Kind, DateInput Date,
        BurialTarget? Target = null, string Note = "") : BurialForm(Id, Revision);
    public sealed record Series(Guid Id, Guid SiteId, Guid Scope, BurialSpaceKind Kind, string Prefix = "", string First = "1",
        string Digits = "2", string Count = "", bool Confirmed = false, string Evidence = "", RestrictionStatus Restriction = RestrictionStatus.Unknown)
        : BurialForm(Id, 0)
    {
        public BurialSeries Numbers => new(Prefix, Number(First), Number(Digits), Number(Count));
        public string Preview
        {
            get
            {
                if (Count.Length == 0) return "1～1,000件";
                try
                {
                    var codes = Numbers.Codes();
                    return $"{codes[0]} ～ {codes[^1]}　{codes.Length}件";
                }
                catch (UseCaseException ex) { return ex.Message; }
            }
        }
        public RegisterBurialSpaces Command(Guid operation) =>
            new(operation, Id, SiteId, Scope, Kind, Numbers, Confirmed ? Evidence : null, Restriction);
        public static int Number(string text) =>
            NumericInput.TryParse(text, out var number) ? number : -1;
    }
    public sealed record Interment(Guid Id, Guid? PriorId, long Revision, IntermentInput Input, DateInput Date, string? Note = null) : BurialForm(Id, Revision);
    public sealed record DeleteSpace(Guid Id, long Revision, bool Delete) : BurialForm(Id, Revision);
    public sealed record VoidRight(Guid Id, long Revision) : BurialForm(Id, Revision);
    public sealed record CancelInterment(Guid Id, long Revision) : BurialForm(Id, Revision);

    public bool Correction => this is Right { PriorId: not null, Succession: false } or Interment { PriorId: not null };
    public bool Consequential => this is DeleteSpace or VoidRight or CancelInterment or Relinquish or Transfer or Right { Succession: true };
    public Permission Access => Correction || this is DeleteSpace or VoidRight or CancelInterment ? Permission.DeleteOrRestore : Permission.EditLedger;

    public string Action => this switch
    {
        DeleteSpace { Delete: true } => "区画を削除",
        DeleteSpace => "区画を復元",
        VoidRight => "使用権を無効にする",
        CancelInterment => "納骨記録を無効にする",
        Series => "連番区画を登録",
        Tablet { Revision: 0 } => "位牌を割り当てる",
        Site { CreateMap: true } => "図面を作成",
        Site or Space or Node when Revision == 0 => "登録する",
        _ when Correction => "記載誤りを訂正",
        Right { Succession: true } => "名義を承継",
        Relinquish => "使用権を返還",
        Transfer { Kind: EntryKind.Split } => "分骨を記録",
        Transfer => "改葬を記録",
        Right => "使用権を登録",
        Interment => "納骨を記録",
        _ => "保存"
    };

    public bool CanSubmit(BurialForm? baseline)
    {
        if (!Consequential && this == baseline) return false;
        return this switch
        {
            Site site => !string.IsNullOrWhiteSpace(site.Input.NameRaw),
            Node node => !string.IsNullOrWhiteSpace(node.Input.NameRaw) && NumericInput.TryParse(node.Order, out _),
            Tablet tablet => tablet.Input.HouseholdId.HasValue || tablet.Input.DeceasedRecordId.HasValue ||
                !string.IsNullOrWhiteSpace(tablet.Input.InscriptionRaw),
            Series series => series.Count.Length > 0 && (!series.Confirmed || !string.IsNullOrWhiteSpace(series.Evidence)),
            Space space => !string.IsNullOrWhiteSpace(space.Input.CodeRaw) &&
                (space.Input.CheckStatus != VerificationStatus.Confirmed || !string.IsNullOrWhiteSpace(space.Input.CheckReasonRaw)),
            Right right => (!right.Succession || !right.Date.IsEmpty) &&
                (right.Input.HouseholdId.HasValue || right.Input.HolderPersonId.HasValue),
            Relinquish release => !release.Date.IsEmpty,
            Transfer move => move.Target is { Usage: not UsageStatus.UnderMaintenance } && !move.Date.IsEmpty,
            Interment interment => interment.Input.DeceasedRecordId != Guid.Empty,
            _ => true
        };
    }
}

internal sealed class BurialTree(IReadOnlyList<LocationDetails> locations)
{
    public IReadOnlyList<LocationDetails> Nodes { get; } = locations;
    public IReadOnlyList<LocationDetails> Roots { get; } = locations.Where(n => n.ParentId is null).ToArray();
    private readonly Dictionary<Guid, LocationDetails> byId = locations.ToDictionary(n => n.Id);
    private readonly Dictionary<Guid, LocationDetails[]> children = locations.Where(n => n.ParentId.HasValue)
        .GroupBy(n => n.ParentId!.Value).ToDictionary(g => g.Key, g => g.ToArray());
    public LocationDetails[]? Children(LocationDetails node) => children.GetValueOrDefault(node.Id);
    public LocationDetails? Find(Guid? id) => id is { } key ? byId.GetValueOrDefault(key) : null;

    public string Path(Guid id) => string.Join(" › ", Ancestors(id).Reverse().Select(n => n.NameRaw));
    public bool Contains(Guid? scope, Guid id) => scope is null || Ancestors(id).Any(n => n.Id == scope);

    private IEnumerable<LocationDetails> Ancestors(Guid id)
    {
        var visited = new HashSet<Guid>();
        for (var node = Find(id); node is not null && visited.Add(node.Id); node = Find(node.ParentId)) yield return node;
    }
}

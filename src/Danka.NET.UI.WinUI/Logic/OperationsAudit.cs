using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;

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
            _ => "利用者不明"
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
        var scalar = before.ValueKind == JsonValueKind.Object || after.ValueKind == JsonValueKind.Object
            ? "" : AuditText.ScalarField(Event.Action);
        Compare(before, after, "", scalar);
        return result;

        void Compare(JsonElement left, JsonElement right, string field, string key)
        {
            if (left.ValueKind != JsonValueKind.Undefined && right.ValueKind != JsonValueKind.Undefined &&
                JsonElement.DeepEquals(left, right)) return;
            if ((left.ValueKind == JsonValueKind.Object || right.ValueKind == JsonValueKind.Object) &&
                left.ValueKind is JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined &&
                right.ValueKind is JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined)
            {
                foreach (var name in Keys(left).Union(Keys(right)))
                {
                    if (Technical(name, Value(left, name)) || Technical(name, Value(right, name))) continue;
                    var path = field.Length == 0 ? AuditText.Field(name) : field + "・" + AuditText.Field(name);
                    Compare(Value(left, name), Value(right, name), path, name);
                }
                return;
            }
            if (left.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined &&
                right.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return;
            result.Add(new(field.Length == 0 ? AuditText.Field(key) : field,
                AuditText.Value(Event.EntityType, key, left), AuditText.Value(Event.EntityType, key, right)));
        }

        static IEnumerable<string> Keys(JsonElement element) => element.ValueKind == JsonValueKind.Object
            ? element.EnumerateObject().Select(p => p.Name) : [];
        static JsonElement Value(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var value) ? value : default;
    }

    public IReadOnlyList<(string Field, string Value)> RecordedValues()
    {
        using var document = JsonDocument.Parse(Event.ChangesJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return [];
        if (root.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Object) root = changes;
        var result = new List<(string, string)>();
        Add(root, "");
        return result;

        void Add(JsonElement data, string parent)
        {
            foreach (var field in data.EnumerateObject())
            {
                if (field.Name is "formatVersion" or "before" or "after" || field.Value.ValueKind == JsonValueKind.Null ||
                    Technical(field.Name, field.Value)) continue;
                var label = parent + AuditText.Field(field.Name);
                if (field.Value.ValueKind == JsonValueKind.Object) Add(field.Value, label + "・");
                else result.Add((label, AuditText.Value(Event.EntityType, field.Name, field.Value)));
            }
        }
    }

    private bool Technical(string name, JsonElement value) =>
        name is "Revision" or "InputContentSequence" or "sequence" or "SnapshotContentSequence" or "SnapshotSequence" or
            "ContentChangeSequence" or "SecurityVersion" or "DefinitionJson" or "ContentDigest" or "PlacementDigest" ||
        Event.EntityType == "BasicLookup" && name == "Code" ||
        name.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String && value.TryGetGuid(out _);

    public string FormatChanges()
    {
        using var document = JsonDocument.Parse(Event.ChangesJson);
        return JsonSerializer.Serialize(document.RootElement, Presentation);
    }
}

internal sealed record AuditChange(string Field, string Before, string After);

internal sealed record AuditFilter(string Actor = "", string Entity = "", DateTimeOffset? From = null, DateTimeOffset? To = null)
{
    public static string Name(AppUserDetails user) => $"{user.DisplayName}（{user.LoginName}）";

    public AuditConditions Conditions(IEnumerable<AppUserDetails> users)
    {
        ActorKind? kind = Actor switch
        {
            "" => null, "復旧" => ActorKind.Recovery, "システム" => ActorKind.System, _ => ActorKind.User
        };
        Guid? id = kind == ActorKind.User ? users.Single(user => Name(user) == Actor).Id : null;
        return new(From: From is { } from ? DateOnly.FromDateTime(from.Date) : null,
            To: To is { } to ? DateOnly.FromDateTime(to.Date) : null, ActorKind: kind, ActorUserId: id, Entity: Entity);
    }
}

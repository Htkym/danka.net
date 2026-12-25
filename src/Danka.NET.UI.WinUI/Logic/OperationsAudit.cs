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
                => $"{user.DisplayName}（{user.LoginName}）",
            _ => entry.ActorUserId?.ToString() ?? "利用者不明"
        };
        return new(entry, actor);
    }

    public string FormatChanges()
    {
        using var document = JsonDocument.Parse(Event.ChangesJson);
        return JsonSerializer.Serialize(document.RootElement, Presentation);
    }
}

internal sealed record AuditFilter(string Time = "", string Actor = "", string Entity = "", string Action = "")
{
    public IReadOnlyList<AuditRow> Apply(IReadOnlyList<AuditRow> rows)
    {
        if (Time.Length == 0 && Actor.Length == 0 && Entity.Length == 0 && Action.Length == 0) return rows;
        var time = SearchText.Normalize(Time).Replace('-', '/');
        return rows.Where(row =>
            row.LocalTime.Contains(time, StringComparison.Ordinal) &&
            (Actor.Length == 0 || row.Actor == Actor) &&
            (Entity.Length == 0 || row.Event.EntityType == Entity) &&
            (Action.Length == 0 || row.Event.Action == Action)).ToArray();
    }
}

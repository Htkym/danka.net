using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Genealogy;

namespace Danka.NET.Application.Genealogy;

public static class FamilyCardText
{
    public const string Unlinked = "まだ線でつながっていない世帯メンバー";

    public static string Caption(FamilyMember member)
    {
        var state = member.DeathDate is not null ? "故人" : member.IsRepresentative ? "代表者" : "存命";
        if (member.IsExternal) return $"{state}　別世帯";
        var relation = member.RelationLabelRaw ?? member.RelationshipRaw;
        return relation is null or "" or "本人" ? state : $"{state}　{relation}";
    }

    public static string Dates(FamilyMember member)
    {
        var date = member.DeathDate ?? member.BirthDate;
        if (date is null) return "";
        var text = !string.IsNullOrWhiteSpace(date.RawText) ? date.RawText : Gregorian(date);
        if (text.Length > 0) text = (member.DeathDate is null ? "生 " : "没 ") + text;
        return string.IsNullOrWhiteSpace(member.Age) ? text : $"{text}　{member.Age}".Trim();
    }

    private static string Gregorian(HistoricalDate date) =>
        (date.GregorianYear is int year ? $"{year}年" : "") +
        (date.Month is int month ? $"{month}月" : "") + (date.Day is int day ? $"{day}日" : "");
}

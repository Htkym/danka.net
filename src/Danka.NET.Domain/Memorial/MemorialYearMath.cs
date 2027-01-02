using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Memorial;

public static class MemorialYearMath
{
    public static IReadOnlyList<int> Standard { get; } = Array.AsReadOnly<int>([1, 3, 7, 13, 17, 23, 27, 33, 37, 50, 100]);

    public static int OffsetFromAnniversaryNumber(int number) => number switch
    {
        1 => 1,
        >= 2 and <= 999 => number - 1,
        _ => throw new ArgumentOutOfRangeException(nameof(number))
    };

    public static int AnniversaryNumberFromOffset(int offset) => offset switch
    {
        1 => 1,
        >= 2 and <= 9998 => offset + 1,
        _ => throw new ArgumentOutOfRangeException(nameof(offset))
    };

    public static string DefaultLabel(int number) => number == 1 ? "一周忌" : $"{JapaneseDateFormatter.ToKanjiNumber(number)}回忌";

    public static int AnniversaryNumber(int offset, string label) =>
        offset == 1 && label == "二回忌" ? 2 : AnniversaryNumberFromOffset(offset);

    public static MemorialRuleItem CreateItem(Guid ruleId, int number) => new()
    {
        Id = Guid.NewGuid(), RuleSetId = ruleId, ItemCode = $"N{number}",
        Label = DefaultLabel(number), YearOffset = OffsetFromAnniversaryNumber(number), SortOrder = number
    };

    public static int TargetDeathYear(int targetYear, int yearOffset) => targetYear - yearOffset;
}

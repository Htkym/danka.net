namespace Danka.NET.Domain.Common;

internal static class DomainValidation
{
    public static DomainValidationException Exception(string code, string field, string message) =>
        new([new DomainIssue(code, field, message)]);

    public static bool IsKnown<TEnum>(TEnum value) where TEnum : struct, Enum => Enum.IsDefined(value);
}

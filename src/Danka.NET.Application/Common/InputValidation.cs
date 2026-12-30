using System.Text;
using Danka.NET.Domain.Text;
using ZenValidation;

namespace Danka.NET.Application.Common;

internal static class InputValidation
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    internal const string InvalidText = "{PropertyName}の入力と文字数を確認してください。";
    internal const string InvalidUtf8 = "{PropertyName}に保存できない文字が含まれています。";

    internal static bool IsValidUtf8(string? value)
    {
        try { if (value is not null) _ = StrictUtf8.GetByteCount(value); }
        catch (EncoderFallbackException) { return false; }
        return true;
    }

    internal static void Text(string? value, string label, int maximum, bool required = false) =>
        ValidationGuard.EnsureValid(TextFieldValidator.ValidateFirst(new(value, label, maximum, required)));

    internal static string Search(string? text, int? take = null, int skip = 0, Func<UseCaseException>? invalidRange = null, Guid? householdId = null)
    {
        var result = ListQueryValidator.ValidateFirst(new(text, take, skip, householdId));
        if (!result.IsValid && invalidRange is not null && result[0].PropertyName != nameof(ListQuery.Search))
            throw invalidRange();
        ValidationGuard.EnsureValid(result);
        return SearchText.Normalize(text);
    }
}

internal readonly record struct TextField(string? Value, string Label, int Maximum, bool Required);

[ZenValidator]
internal sealed partial class TextFieldValidator : Validator<TextField>
{
    protected override void DefineRules(RuleBuilder<TextField> rules)
    {
        rules.For(x => x.Value)
            .Must((in TextField x, string? value) => (!x.Required || !string.IsNullOrWhiteSpace(value)) && (value == null || value.Length <= x.Maximum))
            .WithMessage((in TextField x, string? _) => $"{x.Label}の入力と文字数を確認してください。")
            .Must(InputValidation.IsValidUtf8)
            .WithMessage((in TextField x, string? _) => $"{x.Label}に保存できない文字が含まれています。");
    }
}

internal readonly record struct ListQuery(string? Search, int? Take, int Skip, Guid? HouseholdId);

[ZenValidator]
internal sealed partial class ListQueryValidator : Validator<ListQuery>
{
    private const string InvalidRange = "一覧の表示範囲を確認してください。";

    protected override void DefineRules(RuleBuilder<ListQuery> rules)
    {
        rules.For(x => x.Search).MaxLength(1024).WithMessage(InputValidation.InvalidText)
            .Must(InputValidation.IsValidUtf8).WithMessage(InputValidation.InvalidUtf8).WithName("検索語");
        rules.For(x => x.Take).Must(take => take is null or >= 1 and <= 100).WithMessage(InvalidRange);
        rules.For(x => x.Skip).GreaterThanOrEqualTo(0).WithMessage(InvalidRange);
        rules.For(x => x.HouseholdId).Must(id => id != Guid.Empty).WithMessage(InvalidRange);
    }
}

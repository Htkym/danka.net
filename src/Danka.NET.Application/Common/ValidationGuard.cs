using Zendiator;
using ZenValidation;

namespace Danka.NET.Application.Common;

internal static class ValidationGuard
{
    internal static void EnsureValid(ValidationResult result)
    {
        if (result.IsValid) return;
        var error = result[0];
        var code = error.ErrorCode switch
        {
            "NotEmpty" or "NotNull" or "NotEqual" or "MaxLength" or "Must" or
                "GreaterThanOrEqualTo" or "InclusiveBetween" or "IsInEnum" => "VALIDATION_FAILED",
            _ => error.ErrorCode
        };
        throw new UseCaseException(code, error.Message);
    }
}

[Middleware(typeof(ValidationFailure<>))]
internal sealed class UseCaseErrorsAttribute : Attribute;

internal sealed class ValidationFailure<TRequest>
{
    public void Finally(in TRequest request, UseCaseErrorsAttribute attribute, SendExitInfo exit)
    {
        if (exit.Error is ValidationException error) ValidationGuard.EnsureValid(error.Result);
    }
}

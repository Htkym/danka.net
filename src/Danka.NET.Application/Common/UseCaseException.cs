namespace Danka.NET.Application.Common;

/// <summary>A safe error intended for the application UI; never include database text or credentials.</summary>
public sealed class UseCaseException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

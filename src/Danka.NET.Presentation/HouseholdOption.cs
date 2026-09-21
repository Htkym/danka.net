namespace Danka.NET.Presentation;

public sealed record HouseholdOption(Guid Id, string DisplayName, bool IsActive)
{
    public override string ToString() => DisplayName;
}

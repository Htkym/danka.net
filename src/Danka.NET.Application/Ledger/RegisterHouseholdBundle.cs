using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record InitialFamilyMember(PersonInput Person, string? RelationshipRaw = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DharmaNameInput? LivingName { get; init; }
    public override string ToString() => nameof(InitialFamilyMember);
}

public sealed record RegisterHouseholdBundle(Guid OperationId, Guid HouseholdId, HouseholdInput Input,
    InitialFamilyMember Representative, IReadOnlyList<InitialFamilyMember> Family, bool GeneratedCode = false) : ICommand<HouseholdSaveResult>
{
    public override string ToString() => nameof(RegisterHouseholdBundle);
}

[Handler]
public sealed class RegisterHouseholdBundleHandler(HouseholdService households) : ICommandHandler<RegisterHouseholdBundle, HouseholdSaveResult>
{
    public ValueTask<HouseholdSaveResult> HandleAsync(RegisterHouseholdBundle request, CancellationToken cancellationToken) =>
        households.RegisterAsync(request, cancellationToken);
}

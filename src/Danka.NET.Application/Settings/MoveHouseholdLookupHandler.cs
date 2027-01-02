using Zendiator;

namespace Danka.NET.Application.Settings;

[Handler]
public sealed class MoveHouseholdLookupHandler(DirectorySettingsService service) : ICommandHandler<MoveHouseholdLookup, DirectorySettings>
{
    public ValueTask<DirectorySettings> HandleAsync(MoveHouseholdLookup request, CancellationToken cancellationToken) =>
        service.MoveLookupAsync(request, cancellationToken);
}

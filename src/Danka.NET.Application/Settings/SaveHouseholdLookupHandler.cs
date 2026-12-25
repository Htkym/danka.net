using Zendiator;

namespace Danka.NET.Application.Settings;

[Handler]
public sealed class SaveHouseholdLookupHandler(DirectorySettingsService service) : ICommandHandler<SaveHouseholdLookup, LookupOption>
{
    public ValueTask<LookupOption> HandleAsync(SaveHouseholdLookup request, CancellationToken cancellationToken) => service.SaveLookupAsync(request, cancellationToken);
}

using Zendiator;

namespace Danka.NET.Application.Storage;

[Handler]
public sealed class SaveProtectionConfigurationHandler(WorkspaceProtectionService service) : ICommandHandler<SaveProtectionConfiguration, ProtectionConfiguration>
{
    public ValueTask<ProtectionConfiguration> HandleAsync(SaveProtectionConfiguration request, CancellationToken cancellationToken) => service.SaveConfigurationAsync(request, cancellationToken);
}

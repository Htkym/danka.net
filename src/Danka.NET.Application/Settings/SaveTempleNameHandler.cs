using Zendiator;

namespace Danka.NET.Application.Settings;

[Handler]
public sealed class SaveTempleNameHandler(DirectorySettingsService service) : ICommandHandler<SaveTempleName, DirectorySettings>
{
    public ValueTask<DirectorySettings> HandleAsync(SaveTempleName request, CancellationToken cancellationToken) => service.SaveTempleNameAsync(request, cancellationToken);
}

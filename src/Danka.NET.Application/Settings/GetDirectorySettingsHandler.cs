using Zendiator;

namespace Danka.NET.Application.Settings;

public sealed class GetDirectorySettingsHandler(DirectorySettingsService service) : IQueryHandler<GetDirectorySettings, DirectorySettings>
{
    public ValueTask<DirectorySettings> HandleAsync(GetDirectorySettings request, CancellationToken cancellationToken) => service.GetAsync(cancellationToken);
}

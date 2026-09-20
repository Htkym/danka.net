using Zendiator;

namespace Danka.NET.Application.Maps;

public sealed class SaveMapDraftHandler(MapService service) : ICommandHandler<SaveMapDraft, MapSaveResult>
{
    public ValueTask<MapSaveResult> HandleAsync(SaveMapDraft request, CancellationToken cancellationToken) => service.SaveDraftAsync(request, cancellationToken);
}

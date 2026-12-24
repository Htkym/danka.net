using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class ExportVisitorGuideHandler(VisitorGuideService service) : ICommandHandler<ExportVisitorGuide, VisitorGuideExportResult>
{
    public ValueTask<VisitorGuideExportResult> HandleAsync(ExportVisitorGuide request, CancellationToken cancellationToken) => service.ExportAsync(request, cancellationToken);
}

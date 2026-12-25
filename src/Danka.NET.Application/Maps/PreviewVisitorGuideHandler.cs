using Zendiator;
namespace Danka.NET.Application.Maps;
[Handler]
public sealed class PreviewVisitorGuideHandler(VisitorGuideService service) : IQueryHandler<PreviewVisitorGuide, VisitorGuidePreview>
{
    public ValueTask<VisitorGuidePreview> HandleAsync(PreviewVisitorGuide request, CancellationToken cancellationToken) => service.PreviewAsync(request, cancellationToken);
}

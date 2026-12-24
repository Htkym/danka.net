using Zendiator;

namespace Danka.NET.Application.Assets;

[Handler]
public sealed class ImportMapImageHandler(MapImageService service) : ICommandHandler<ImportMapImage, ImageImportResult>
{
    public ValueTask<ImageImportResult> HandleAsync(ImportMapImage request, CancellationToken cancellationToken) => service.ImportAsync(request, cancellationToken);
}

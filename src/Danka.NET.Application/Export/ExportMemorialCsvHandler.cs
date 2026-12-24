using Zendiator;

namespace Danka.NET.Application.Export;

[Handler]
public sealed class ExportMemorialCsvHandler(MemorialCsvService service) : ICommandHandler<ExportMemorialCsv, MemorialCsvExportResult>
{
    public ValueTask<MemorialCsvExportResult> HandleAsync(ExportMemorialCsv request, CancellationToken cancellationToken) => service.ExportAsync(request, cancellationToken);
}

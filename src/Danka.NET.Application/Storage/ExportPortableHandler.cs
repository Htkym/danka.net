using Zendiator;

namespace Danka.NET.Application.Storage;

[Handler]
public sealed class ExportPortableHandler(WorkspaceProtectionService protection) : ICommandHandler<ExportPortable, WorkspaceArchiveResult>
{
    public ValueTask<WorkspaceArchiveResult> HandleAsync(ExportPortable request, CancellationToken cancellationToken) =>
        protection.ExportPortableAsync(request.Destination, request.RecoveryCode, request.PersonalDataExportConfirmed, cancellationToken);
}

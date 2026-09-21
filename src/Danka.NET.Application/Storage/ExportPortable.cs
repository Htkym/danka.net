using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record ExportPortable(string Destination, string RecoveryCode, bool PersonalDataExportConfirmed) : ICommand<WorkspaceArchiveResult>
{
    public override string ToString() => nameof(ExportPortable);
}

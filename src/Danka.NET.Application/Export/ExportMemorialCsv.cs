using Zendiator;
namespace Danka.NET.Application.Export;
public sealed record ExportMemorialCsv(Guid RuleSetId, int TargetYear, long ExpectedContentSequence, string Destination, bool PersonalDataExportConfirmed = false) : ICommand<MemorialCsvExportResult>
{
    public override string ToString() => nameof(ExportMemorialCsv);
}

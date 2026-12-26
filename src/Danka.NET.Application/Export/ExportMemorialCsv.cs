using Danka.NET.Application.Memorial;
using Zendiator;

namespace Danka.NET.Application.Export;

public enum MemorialCsvKind { Review, MailMerge }

public sealed record ExportMemorialCsv(Guid RuleSetId, int TargetYear, long ExpectedContentSequence, string Destination,
    bool PersonalDataExportConfirmed = false, MemorialCsvKind Kind = MemorialCsvKind.Review,
    MemorialFilter? Filter = null, MemorialSheet? Sheet = null) : ICommand<MemorialCsvExportResult>
{
    public override string ToString() => nameof(ExportMemorialCsv);
}

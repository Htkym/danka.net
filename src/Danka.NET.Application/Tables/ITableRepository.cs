using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;

namespace Danka.NET.Application.Tables;

public interface ITableRepository
{
    ValueTask<IReadOnlyList<TableExportTemplate>> ListAsync(CancellationToken token);
    ValueTask<TableExportTemplate?> FindAsync(Guid id, CancellationToken token);
    void Add(TableExportTemplate template);
    void Update(TableExportTemplate template);
    ValueTask<IReadOnlyList<TableSubject>> SubjectsAsync(TableTemplateDefinition definition, Guid[]? ids, CancellationToken token);
}

public sealed record TableSubject(Guid Id, string Name, string? Reading, string? DharmaName,
    HistoricalDate? DeathDate, string? RecordedAge, string? Address, string? Phone, IReadOnlyList<TableHousehold> Homes,
    string? BurialSpaces)
{
    public override string ToString() => nameof(TableSubject);
}

public sealed record TableHousehold(Guid Id, string Name, string? Representative, string? RepresentativeReading,
    string? District, string? Category, string? Address, string? Phone, int? Fee, GraveStatus GraveStatus, int BuddhaCount)
{
    public override string ToString() => nameof(TableHousehold);
}

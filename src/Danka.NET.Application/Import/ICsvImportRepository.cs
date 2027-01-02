using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Import;

public sealed record ImportHousehold(Guid Id, string? Code, string Name, string? Address, string? Phone, bool Deleted, Guid? Representative)
{
    public override string ToString() => nameof(ImportHousehold);
}

public sealed record ImportPerson(Guid Id, Guid? HouseholdId, string Name, bool Deleted, bool Deceased, string? DharmaName, string? DharmaReading)
{
    public override string ToString() => nameof(ImportPerson);
}

public sealed record ImportDeath(Guid HouseholdId, string SecularName)
{
    public override string ToString() => nameof(ImportDeath);
}

public sealed record ImportLookup(Guid Id, LookupKind Kind, string Code, string Name)
{
    public override string ToString() => nameof(ImportLookup);
}

public sealed record ImportLocation(Guid SiteId, string Site, Guid Id, Guid? ParentId, string Name)
{
    public override string ToString() => nameof(ImportLocation);
}

public sealed record ImportSpace(Guid Scope, string CodeKey)
{
    public override string ToString() => nameof(ImportSpace);
}


public sealed record CsvReferences(IReadOnlyList<ImportHousehold> Households, IReadOnlyList<ImportPerson> People,
    IReadOnlyList<ImportDeath> Deaths, IReadOnlyList<ImportLookup> Lookups, IReadOnlyList<ImportLocation> Locations, IReadOnlyList<ImportSpace> Spaces);

public interface ICsvImportRepository
{
    ValueTask<CsvReferences> ReadAsync(CsvImportKind kind, CancellationToken token);
    ValueTask<IReadOnlyList<CsvImportHistoryItem>> HistoryAsync(CancellationToken token);
    void Add(CsvImportBatch batch);
    ValueTask<CsvImportBatch> StageUndoAsync(Guid batchId, CancellationToken token);
}

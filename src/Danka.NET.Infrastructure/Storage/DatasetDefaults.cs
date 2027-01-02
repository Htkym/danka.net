using Danka.NET.Application.Tables;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Storage;

internal static class DatasetDefaults
{
    internal static void Seed(DankaDbContext db, Guid administratorId, DateTimeOffset now)
    {
        MemorialDefaults.Seed(db, administratorId, now);
        var existing = db.Set<TableExportTemplate>().Where(t => !t.IsDeleted && t.BuiltInKey != null)
            .Select(t => t.BuiltInKey).ToHashSet();
        db.AddRange(TableTemplates.BuiltIns(now).Where(t => !existing.Contains(t.BuiltInKey)));
    }
}

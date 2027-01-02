using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>The previously shipped definition, used only to verify and migrate that exact format.</summary>
internal sealed class Version1DatasetContext(DbContextOptions<DankaDbContext> options) : DankaDbContext(options)
{
    protected override int ModelVersion => 1;
}

internal sealed class Version2DatasetContext(DbContextOptions<DankaDbContext> options) : DankaDbContext(options)
{
    protected override int ModelVersion => 2;
}

internal sealed class Version3DatasetContext(DbContextOptions<DankaDbContext> options) : DankaDbContext(options)
{
    protected override int ModelVersion => 3;
}

internal sealed class Version4DatasetContext(DbContextOptions<DankaDbContext> options) : DankaDbContext(options)
{
    protected override int ModelVersion => 4;
}

using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>The normalized dataset store. Application use cases own authorization and transactions.</summary>
public class DankaDbContext(DbContextOptions<DankaDbContext> options, TimeProvider? timeProvider = null) : DbContext(options)
{
    protected virtual int ModelVersion => DatasetMetadata.CurrentSchemaVersion;
    internal static DankaDbContext ForVersion(DbContextOptions<DankaDbContext> options, int version, TimeProvider? clock = null) =>
        version switch
        {
            1 => new Version1DatasetContext(options),
            2 => new Version2DatasetContext(options),
            3 => new Version3DatasetContext(options),
            4 => new Version4DatasetContext(options),
            DatasetMetadata.CurrentSchemaVersion => new DankaDbContext(options, clock),
            _ => throw new ArgumentOutOfRangeException(nameof(version))
        };

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    internal void CreateSchema()
    {
        if (Database.EnsureCreated() && ModelVersion >= 3)
            SearchIndex.Create((Microsoft.Data.Sqlite.SqliteConnection)Database.GetDbConnection(), null);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PrepareWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void PrepareWrites()
    {
        ChangeTracker.DetectChanges();
        var parents = ChangeTracker.Entries<Entity>().ToDictionary(entry => (entry.Metadata.ClrType, entry.Entity.Id));
        foreach (var child in ChangeTracker.Entries().Where(entry => entry.Entity is MapShape or MapFacility &&
            entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray())
        {
            var revisionId = child.Entity is MapShape shape ? shape.MapRevisionId : ((MapFacility)child.Entity).MapRevisionId;
            if (!parents.TryGetValue((typeof(MapRevision), revisionId), out var parent) || parent.State == EntityState.Deleted)
                throw new InvalidOperationException("Map changes require the draft and its expected revision to be tracked.");
            var revision = (MapRevision)parent.Entity;
            if (revision.Status != MapRevisionStatus.Draft ||
                (parent.State != EntityState.Added && (MapRevisionStatus)parent.Property(nameof(MapRevision.Status)).OriginalValue! != MapRevisionStatus.Draft))
                throw new InvalidOperationException("Only the contents of a draft map can be changed.");
            if (parent.State == EntityState.Unchanged) parent.Property(value => value.Revision).IsModified = true;
        }
        foreach (var resource in ChangeTracker.Entries<GuideTemplateResource>().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray())
        {
            if (!parents.TryGetValue((typeof(GuideTemplateSettings), resource.Entity.TemplateSettingsId), out var parent) || parent.State == EntityState.Deleted)
                throw new InvalidOperationException("Template resource changes require their aggregate and its expected revision to be tracked.");
            if (parent.State == EntityState.Unchanged) parent.Property(value => value.Revision).IsModified = true;
        }
        var dates = ChangeTracker.Entries().Where(entry => entry.Metadata.IsOwned()).ToArray();
        foreach (var date in dates)
        {
            if (date.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            var ownership = date.Metadata.FindOwnership()!;
            var id = (Guid)date.Property(ownership.Properties[0].Name).CurrentValue!;
            var parent = parents[(ownership.PrincipalEntityType.ClrType, id)];
            if (parent.State == EntityState.Unchanged) parent.Property(value => value.Revision).IsModified = true;
        }
        var now = clock.GetUtcNow();
        foreach (var parent in parents.Values)
        {
            if (ModelVersion >= 3 && parent.State is EntityState.Added or EntityState.Modified)
            {
                switch (parent.Entity)
                {
                    case Household home:
                        home.PhoneKey = SearchText.Normalize(home.PhoneRaw);
                        home.HouseholdCodeKey = home.HouseholdCode is null ? null : SearchText.Identity(home.HouseholdCode);
                        break;
                    case Person person: person.PhoneKey = SearchText.Normalize(person.PhoneRaw); break;
                    case BurialSpace space: space.CodeSearchKey = SearchText.Normalize(space.CodeRaw); break;
                    case PersonSearchAlias alias: alias.IdentityKey = SearchText.Identity(alias.TextRaw) + "\n" + SearchText.Identity(alias.ReadingRaw); break;
                }
            }
            if (parent.State == EntityState.Added)
            {
                parent.Entity.Revision = 1;
                parent.Entity.CreatedAtUtc = now;
                parent.Entity.UpdatedAtUtc = now;
            }
            else if (parent.State == EntityState.Modified)
            {
                parent.Entity.Revision = checked(parent.Property(value => value.Revision).OriginalValue + 1);
                parent.Entity.UpdatedAtUtc = now;
            }
        }
        // Owned partial dates share their parent's physical row and concurrency token.
        // Synchronize both originals and writes, including replaced or removed owned values.
        foreach (var date in dates)
        {
            var ownership = date.Metadata.FindOwnership()!;
            var id = (Guid)date.Property(ownership.Properties[0].Name).CurrentValue!;
            var parent = parents[(ownership.PrincipalEntityType.ClrType, id)];
            date.Property("Revision").OriginalValue = parent.Property(value => value.Revision).OriginalValue;
            date.Property("Revision").CurrentValue = parent.Entity.Revision;
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        LedgerSchema.Configure(modelBuilder, ModelVersion);
        BurialSchema.Configure(modelBuilder, ModelVersion);
        MapSchema.Configure(modelBuilder, ModelVersion);
        SystemSchema.Configure(modelBuilder, ModelVersion);
        DatasetSchema.ConfigureCommon(modelBuilder, ModelVersion);
    }
}

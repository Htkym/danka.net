using System.Security.Cryptography;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests;

public sealed class DatasetSchemaTests : IDisposable
{
    [Theory]
    [InlineData(1, "847A0F609AAD9B647AC0BC79A328FA83F0B113E8884876569A132D7EF0086844")]
    [InlineData(2, "C0B2F8A4F80A7EEA9040B5E7BB0E6A1EF848CEADCFCAE3672E46FA533E9003C6")]
    [InlineData(3, "69EE6A1857F207BFECEF590990FA60114CA23C4B4223DB7BC1D33FEA38A45272")]
    [InlineData(4, "301E75F52261900375EE7243A37E85AA6A0ED7826F98A55B5527429EB0612FC0")]
    [InlineData(DatasetMetadata.CurrentSchemaVersion, DatasetSchemaValidator.CurrentFingerprint)]
    public void CompiledSchemaMatchesStartupFingerprint(int version, string expected)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, version);
        db.CreateSchema();
        Assert.Equal(expected, DatasetSchemaValidator.Fingerprint(connection));
    }

    private readonly string directory = Path.Combine(Path.GetTempPath(), "Danka.NET.SchemaTests", Guid.NewGuid().ToString("N"));
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private readonly SqliteConnection connection;
    private readonly DbContextOptions<DankaDbContext> options;

    public DatasetSchemaTests()
    {
        Directory.CreateDirectory(directory);
        connection = EncryptedSqlite.Open(Path.Combine(directory, "data.db"), key, true);
        options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options;
        using var db = new DankaDbContext(options);
        db.Database.EnsureCreated();
    }

    [Fact]
    public void KinshipChecksRestrictEndpointsLineageAndActiveDuplicates()
    {
        using var db = new DankaDbContext(options);
        var first = new Person { Id = Guid.NewGuid(), NameRaw = "架空の甲" };
        var second = new Person { Id = Guid.NewGuid(), NameRaw = "架空の乙" };
        if (first.Id.CompareTo(second.Id) > 0) (first, second) = (second, first);
        db.AddRange(first, second);
        db.SaveChanges();
        Reject(first.Id, first.Id, KinshipKind.ParentChild, LineageKind.Standard);
        Reject(first.Id, second.Id, KinshipKind.ParentChild, LineageKind.FormerSpouse);
        Reject(first.Id, second.Id, KinshipKind.Spouse, LineageKind.Adopted);
        Reject(second.Id, first.Id, KinshipKind.Spouse, LineageKind.Standard);
        db.Add(new KinshipLink { Id = Guid.NewGuid(), FirstPersonId = first.Id, SecondPersonId = second.Id, Kind = KinshipKind.Spouse });
        db.SaveChanges();
        Reject(first.Id, second.Id, KinshipKind.Spouse, LineageKind.FormerSpouse, 2067);

        void Reject(Guid from, Guid to, KinshipKind kind, LineageKind lineage, int expected = 275)
        {
            using var attempt = new DankaDbContext(options);
            attempt.Add(new KinshipLink { Id = Guid.NewGuid(), FirstPersonId = from, SecondPersonId = to, Kind = kind, LineageKind = lineage });
            var error = Assert.Throws<DbUpdateException>(() => attempt.SaveChanges());
            Assert.Equal(expected, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        }
    }

    [Fact]
    public void DharmaRevisionCannotReferenceAnotherPerson()
    {
        using var db = new DankaDbContext(options);
        var original = new Person { Id = Guid.NewGuid(), NameRaw = "原記載者" };
        var other = new Person { Id = Guid.NewGuid(), NameRaw = "別の人物" };
        var name = new DharmaNameRecord { Id = Guid.NewGuid(), PersonId = original.Id, NameRaw = "寿号", Status = CurrentRecordStatus.Historical };
        db.AddRange(original, other, name);
        db.SaveChanges();
        db.Add(new DharmaNameRecord { Id = Guid.NewGuid(), PersonId = other.Id, NameRaw = "改訂", CorrectionOfId = name.Id });
        var error = Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
    }

    [Fact, Trait("Acceptance", "T-ARC-02"), Trait("Acceptance", "T-LED-03"), Trait("Acceptance", "T-LED-06")]
    public void SchemaIsNormalizedAndRoundTripsOriginalPartialDatesAndRelationships()
    {
        var person = new Person { Id = Guid.NewGuid(), NameRaw = "髙﨑辻\U000E0100", SearchKey = "検索", BirthDate = new HistoricalDate { RawText = "旧暦不詳" } };
        var deceased = new DeceasedRecord { Id = Guid.NewGuid(), PersonId = person.Id, SecularNameRaw = "原記載", RecordedAgeText = "八十一", DeathDate = new HistoricalDate { RawText = "昭和某年" } };
        var first = new Household { Id = Guid.NewGuid(), DisplayNameRaw = "甲家" };
        var second = new Household { Id = Guid.NewGuid(), DisplayNameRaw = "乙家" };
        using (var db = new DankaDbContext(options))
        {
            db.AddRange(person, deceased, first, second,
                new DeceasedHouseholdLink { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Id, HouseholdId = first.Id },
                new DeceasedHouseholdLink { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Id, HouseholdId = second.Id });
            db.SaveChanges();
        }
        using var reopened = new DankaDbContext(options);
        Assert.Equal(person.NameRaw, reopened.Set<Person>().Single().NameRaw);
        Assert.Equal("旧暦不詳", reopened.Set<Person>().Single().BirthDate!.RawText);
        Assert.Equal("八十一", reopened.Set<DeceasedRecord>().Single().RecordedAgeText);
        Assert.Null(reopened.Set<DeceasedRecord>().Single().DeathDate.GregorianYear);
        Assert.Equal(2, reopened.Set<DeceasedHouseholdLink>().Count());
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "SELECT s.name, fk.[from], fk.on_delete FROM sqlite_schema AS s, pragma_foreign_key_list(s.name) AS fk WHERE s.type = 'table' AND fk.on_delete <> 'RESTRICT'";
        using (var keys = pragma.ExecuteReader())
        {
            Assert.True(keys.Read());
            Assert.Equal(("MapShape", "LocationNodeId", "SET NULL"), (keys.GetString(0), keys.GetString(1), keys.GetString(2)));
            Assert.False(keys.Read());
        }
        pragma.CommandText = "PRAGMA foreign_key_check";
        using var reader = pragma.ExecuteReader();
        Assert.False(reader.Read());
        Assert.DoesNotContain(reopened.Model.GetEntityTypes(), type => type.GetTableName() is "Entity" or "SoftDeletableEntity" or "HistoricalDate");
    }

    [Fact, Trait("Acceptance", "T-ARC-02"), Trait("Acceptance", "T-LED-07")]
    public void DatabaseRejectsInvalidDatesMissingReferencesDuplicateDeceasedAndUnknownEnums()
    {
        var personId = Guid.NewGuid();
        using (var db = new DankaDbContext(options)) { db.Add(new Person { Id = personId, NameRaw = "架空" }); db.SaveChanges(); }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new DeceasedRecord { Id = Guid.NewGuid(), PersonId = personId, SecularNameRaw = "架空", DeathDate = new HistoricalDate { Precision = DatePrecision.FullDate, GregorianYear = 2025, Month = 2, Day = 29, SourceCalendar = CalendarKind.Gregorian, GregorianBasis = GregorianBasis.ExplicitGregorian } });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new DeceasedRecord { Id = Guid.NewGuid(), PersonId = personId, SecularNameRaw = "架空" }); db.SaveChanges();
        }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new DeceasedRecord { Id = Guid.NewGuid(), PersonId = personId, SecularNameRaw = "重複" });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new PersonHouseholdLink { Id = Guid.NewGuid(), PersonId = personId, HouseholdId = Guid.NewGuid() });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new BurialSite { Id = Guid.NewGuid(), NameRaw = "架空", Kind = (BurialSiteKind)900 });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
    }

    [Fact, Trait("Acceptance", "T-ARC-04")]
    public void DateAndParentShareRevisionAndAStaleWriterCannotOverwrite()
    {
        using (var db = new DankaDbContext(options)) { db.Add(new Person { Id = Guid.NewGuid(), NameRaw = "架空", BirthDate = new HistoricalDate() }); db.SaveChanges(); }
        using var first = new DankaDbContext(options);
        using var second = new DankaDbContext(options);
        var one = first.Set<Person>().Single(); var stale = second.Set<Person>().Single();
        one.BirthDate = new HistoricalDate { RawText = "更新" }; one.Revision++; first.SaveChanges();
        stale.NameRaw = "古い入力"; stale.Revision++;
        Assert.Throws<DbUpdateConcurrencyException>(() => second.SaveChanges());
        using var actual = new DankaDbContext(options);
        Assert.Equal("更新", actual.Set<Person>().Single().BirthDate!.RawText);
        Assert.Equal("架空", actual.Set<Person>().Single().NameRaw);
    }

    [Fact, Trait("Acceptance", "T-BUR-01"), Trait("Acceptance", "T-BUR-08")]
    public void NumbersAreScopedAndDatabaseAllowsFutureMultipleIntermentsWithoutAllowingDuplicates()
    {
        var site = new BurialSite { Id = Guid.NewGuid(), NameRaw = "架空墓地" };
        var root = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = site.Id, NameRaw = "全体", Kind = LocationKind.Root };
        var area = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = site.Id, ParentId = root.Id, NameRaw = "東", Kind = LocationKind.Area };
        var one = new BurialSpace { Id = Guid.NewGuid(), BurialSiteId = site.Id, NumberingScopeNodeId = root.Id, CodeRaw = "001", CodeKey = "001" };
        var two = new BurialSpace { Id = Guid.NewGuid(), BurialSiteId = site.Id, NumberingScopeNodeId = area.Id, CodeRaw = "001", CodeKey = "001" };
        var person = new Person { Id = Guid.NewGuid(), NameRaw = "架空" };
        var deceased = new DeceasedRecord { Id = Guid.NewGuid(), PersonId = person.Id, SecularNameRaw = "架空" };
        using (var db = new DankaDbContext(options))
        {
            db.AddRange(site, root, area, one, two, person, deceased,
                new IntermentRecord { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Id, BurialSpaceId = one.Id },
                new IntermentRecord { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Id, BurialSpaceId = two.Id });
            db.SaveChanges();
            Assert.Equal(2, db.Set<IntermentRecord>().Count()); // Storage capability only; v0.1 use cases must forbid this second current destination.
        }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new BurialSpace { Id = Guid.NewGuid(), BurialSiteId = site.Id, NumberingScopeNodeId = root.Id, CodeRaw = "001", CodeKey = "001" });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new IntermentRecord { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Id, BurialSpaceId = one.Id });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
    }

    [Fact]
    public void SchemaRejectsOutOfRangeHouseholdsEmptyTabletsAndDuplicateTemplates()
    {
        using var db = new DankaDbContext(options);
        var site = new BurialSite { Id = Guid.NewGuid(), NameRaw = "位牌堂", Kind = BurialSiteKind.MemorialHall };
        var root = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = site.Id, NameRaw = "全体", Kind = LocationKind.Root };
        var slot = new BurialSpace
        {
            Id = Guid.NewGuid(), BurialSiteId = site.Id, NumberingScopeNodeId = root.Id, CodeRaw = "甲", CodeKey = "甲",
            Kind = BurialSpaceKind.MemorialTabletSlot
        };
        db.AddRange(site, root, slot,
            new TableExportTemplate { Id = Guid.NewGuid(), BuiltInKey = "sample", NameRaw = "見本", DefinitionJson = "{}" });
        db.SaveChanges();
        Reject(new Household { Id = Guid.NewGuid(), DisplayNameRaw = "甲", MaintenanceFeeYen = -1 });
        Reject(new Household { Id = Guid.NewGuid(), DisplayNameRaw = "乙", BuddhaCountOverride = 10000 });
        Reject(new MemorialTabletRecord { Id = Guid.NewGuid(), BurialSpaceId = slot.Id, InscriptionRaw = " " });
        Reject(new TableExportTemplate { Id = Guid.NewGuid(), BuiltInKey = "sample", NameRaw = "重複", DefinitionJson = "{}" }, 2067);

        void Reject(Entity entity, int code = 275)
        {
            db.Add(entity);
            var error = Assert.Throws<DbUpdateException>(() => db.SaveChanges());
            Assert.Equal(code, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
            db.ChangeTracker.Clear();
        }
    }

    [Fact, Trait("Acceptance", "T-MAP-06"), Trait("Acceptance", "T-MAP-12")]
    public void DraftUniquenessAndShapesAreEnforcedInTheRealDatabase()
    {
        var site = new BurialSite { Id = Guid.NewGuid(), NameRaw = "架空墓地" };
        var document = new MapDocument { Id = Guid.NewGuid(), BurialSiteId = site.Id, InternalNameRaw = "内部図" };
        var draft = new MapRevision { Id = Guid.NewGuid(), MapDocumentId = document.Id, Version = 1, CanvasWidth = 100, CanvasHeight = 100 };
        using (var db = new DankaDbContext(options)) { db.AddRange(site, document, draft); db.SaveChanges(); }
        using (var db = new DankaDbContext(options))
        {
            db.Add(new MapRevision { Id = Guid.NewGuid(), MapDocumentId = document.Id, Version = 2, CanvasWidth = 100, CanvasHeight = 100 });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
        using (var db = new DankaDbContext(options))
        {
            _ = db.Set<MapRevision>().Single();
            db.Add(new MapShape { MapRevisionId = draft.Id, ShapeId = Guid.NewGuid(), Width = -1, Height = 10 });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
        using var correct = new DankaDbContext(options);
        _ = correct.Set<MapRevision>().Single();
        correct.Add(new MapShape { MapRevisionId = draft.Id, ShapeId = Guid.NewGuid(), X = 12.5, Y = 21.75, Width = 10, Height = 15, Role = MapShapeRole.Structure });
        correct.SaveChanges();
        using var read = new DankaDbContext(options);
        var shape = read.Set<MapShape>().Single();
        Assert.Equal(12.5, shape.X);
        Assert.Equal(MapShapeRole.Structure, shape.Role);
    }

    [Fact, Trait("Acceptance", "T-ARC-04"), Trait("Acceptance", "T-MAP-06")]
    public void ConcurrentShapeEditsRequireTheDraftRevisionAndRollBackTheStaleWrite()
    {
        var site = new BurialSite { Id = Guid.NewGuid(), NameRaw = "架空" };
        var map = new MapDocument { Id = Guid.NewGuid(), BurialSiteId = site.Id, InternalNameRaw = "内部図" };
        var draft = new MapRevision { Id = Guid.NewGuid(), MapDocumentId = map.Id, Version = 1, CanvasWidth = 100, CanvasHeight = 100 };
        using (var db = new DankaDbContext(options))
        {
            db.AddRange(site, map, draft, new MapShape { MapRevisionId = draft.Id, ShapeId = Guid.NewGuid(), Width = 10, Height = 10 });
            db.SaveChanges();
        }
        using var first = new DankaDbContext(options);
        using var second = new DankaDbContext(options);
        _ = first.Set<MapRevision>().Single();
        _ = second.Set<MapRevision>().Single();
        var one = first.Set<MapShape>().Single(); var two = second.Set<MapShape>().Single();
        one.X = 20; first.SaveChanges();
        two.X = 30; Assert.Throws<DbUpdateConcurrencyException>(() => second.SaveChanges());
        using var read = new DankaDbContext(options);
        Assert.Equal(20, read.Set<MapShape>().Single().X);
        Assert.Equal(2, read.Set<MapRevision>().Single().Revision);
        read.ChangeTracker.Clear();
        var detachedFromAggregate = read.Set<MapShape>().Single(); detachedFromAggregate.X = 40;
        Assert.Throws<InvalidOperationException>(() => read.SaveChanges());
    }

    [Fact, Trait("Acceptance", "T-ARC-03"), Trait("Acceptance", "T-LED-10")]
    public void AuditFailureRollsBackBusinessWritesAndDeletingReferencedRowsIsRestricted()
    {
        using var db = new DankaDbContext(options);
        using var transaction = db.Database.BeginTransaction();
        db.Add(new Household { Id = Guid.NewGuid(), DisplayNameRaw = "未確定の家" });
        db.SaveChanges();
        db.Add(new AuditEvent { Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = Guid.NewGuid(), OperationId = Guid.NewGuid(), EntityId = Guid.NewGuid(), EntityType = "Household", Action = "Created" });
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        transaction.Rollback();
        db.ChangeTracker.Clear();
        Assert.Empty(db.Set<Household>());
        var person = new Person { Id = Guid.NewGuid(), NameRaw = "架空" };
        db.AddRange(person, new DeceasedRecord { Id = Guid.NewGuid(), PersonId = person.Id, SecularNameRaw = "架空" });
        db.SaveChanges();
        Assert.Throws<SqliteException>(() => db.Database.ExecuteSql($"DELETE FROM Person WHERE Id = {person.Id}"));
    }

    [Fact, Trait("Acceptance", "T-LED-06"), Trait("Acceptance", "T-ARC-04")]
    public async Task NullableDateCanBeAddedAndRemovedWithoutLosingParentConcurrency()
    {
        Guid personId;
        using (var db = new DankaDbContext(options))
        {
            var person = new Person { Id = Guid.NewGuid(), NameRaw = "架空" };
            db.Add(person); await db.SaveChangesAsync(); personId = person.Id;
        }
        using (var db = new DankaDbContext(options))
        {
            var person = await db.Set<Person>().SingleAsync(); Assert.Null(person.BirthDate);
            person.BirthDate = new HistoricalDate { RawText = "年不詳" };
            await db.SaveChangesAsync(); Assert.Equal(2, person.Revision);
        }
        using (var db = new DankaDbContext(options))
        {
            var person = await db.Set<Person>().SingleAsync(); Assert.Equal("年不詳", person.BirthDate!.RawText);
            person.BirthDate = null;
            await db.SaveChangesAsync(); Assert.Equal(3, person.Revision);
        }
        using var read = new DankaDbContext(options);
        var final = await read.Set<Person>().SingleAsync(); Assert.Equal(personId, final.Id); Assert.Null(final.BirthDate);
    }

    public void Dispose()
    {
        connection.Dispose(); CryptographicOperations.ZeroMemory(key);
        // The fixture created this exact random directory and owns every file in it.
        Directory.Delete(directory, true);
    }
}

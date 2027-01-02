using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Benchmarks;

internal sealed record Temple(int Households, int Audits, int Backups, Guid ImageId, string ImageHash, int ImageBytes, long BackupBytes)
{
    public int Deceased => Households * 5;
    public int Occupied => Households * 4 / 5;
    public static readonly Guid Site = Id(1);
    public static readonly Guid Rule = Id(2);
    private static readonly Guid Root = Id(3);
    private static Guid Id(int group, int row = 0) => new(row, (short)group, 0, new byte[8]);
    public static Guid Home(int row) => Id(7, row);
    public static Guid Space(int row) => Id(4, row);
    public static Guid Record(int row) => Id(5, row);
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly int[] Offsets = [1, 2, 6, 12, 16, 22, 26, 32, 36, 49];

    public static async Task<Temple> CreateAsync(string directory, int households)
    {
        var large = households == 3000;
        var audits = large ? 100000 : 30000;
        var generations = large ? 30 : 1;
        var data = Directory.CreateDirectory(Path.Combine(directory, "data")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(directory, "backups")).FullName;
        var passwords = new PasswordCredentials();
        var bootstrap = new WorkspaceBootstrap(passwords);
        var created = await bootstrap.CreateAsync(data, new("架空寺院", true, "admin", "架空管理者",
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));
        long databaseBytes;
        using (var workspace = created.Workspace)
        {
            using var db = workspace.Database.OpenContext();
            var settings = db.Set<ProtectionSettings>().Single();
            settings.BackupTarget = output;
            settings.RetainedBackupCount = generations;
            Seed(db, households, audits);
            databaseBytes = db.Database.SqlQueryRaw<long>("SELECT page_count * page_size AS Value FROM pragma_page_count, pragma_page_size").Single();
        }
        Console.WriteLine($"Seeded {households} households, {households * 5} deaths, {audits} audits, {databaseBytes} database bytes");
        await using var manager = new LocalWorkspaceManager(bootstrap, passwords);
        await manager.OpenAsync(data);
        using var session = new AuthenticationSession(manager);
        await session.SignInAutomaticallyAsync();
        var png = Background.Create();
        var images = new MapImageService(manager, session, manager, codec: new Background());
        var first = Guid.Empty;
        long size = databaseBytes;
        do
        {
            var image = await images.ImportAsync(new(Guid.NewGuid(), "架空区画図.png", AssetKind.InternalMapImage, png));
            if (first == Guid.Empty) first = image.ImageAssetId;
            size += 2L * png.Length;
        } while (large && size < 300_000_000);
        var clock = new BackupClock();
        var service = new WorkspaceProtectionService(manager, session, new WorkspaceArchiveWriter(manager, clock), manager, clock);
        for (var i = 1; i <= generations; i++)
        {
            clock.Day = i;
            var backup = await service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
            if (backup.State != AutomaticBackupState.Succeeded || backup.ErrorCode is not null)
                throw new InvalidDataException($"Generation {i} failed ({backup.State}, {backup.ErrorCode})");
            Console.WriteLine($"Verified generation {i}/{generations}");
        }
        var files = new DirectoryInfo(output).GetFiles("*.dankabackup");
        if (files.Length != generations || files.Any(file => file.Length < size))
            throw new InvalidDataException("Incorrect archive count or payload size");
        return new(households, audits, generations, first, Convert.ToHexString(SHA256.HashData(png)), png.Length, files.Sum(file => file.Length));
    }

    private static void Seed(DankaDbContext db, int households, int audits)
    {
        using var transaction = db.Database.BeginTransaction();
        var admin = db.Set<AppUser>().Single().Id;
        db.Add(new BurialSite { Id = Site, NameRaw = "架空墓地" });
        db.Add(new LocationNode { Id = Root, BurialSiteId = Site, NameRaw = "全域", Kind = LocationKind.Root });
        db.Add(new MemorialRuleSet
        {
            Id = Rule, NameRaw = "架空寺院規則", RuleSetCode = "SYN", Version = 1, EffectiveFromTargetYear = 2026,
            Status = RuleSetStatus.Confirmed, ConfirmedByUserId = admin, ConfirmedAtUtc = Epoch
        });
        foreach (var offset in Offsets)
            db.Add(new MemorialRuleItem
            {
                Id = Id(6, offset), RuleSetId = Rule, ItemCode = $"Y{offset}", YearOffset = offset, SortOrder = offset,
                Label = offset == 1 ? "一周忌" : $"{offset + 1}回忌"
            });
        for (var n = 0; n < households; n++)
        {
            var home = Home(n);
            var holder = Id(8, n);
            var name = n % 10 == 1 ? $"架空山田{n:D4}" : $"架空佐藤{n:D4}";
            db.Add(new Person { Id = holder, NameRaw = name + " 太郎", ReadingRaw = "かくう たろう", SearchKey = SearchText.Normalize(name + " 太郎") + "\n" + SearchText.Normalize("かくう たろう") });
            db.Add(new Household
            {
                Id = home, DisplayNameRaw = name + "家", SearchKey = SearchText.Normalize(name + "家"),
                AddressRaw = $"架空町{n}番地", PhoneRaw = $"000-0000-{n:D4}", RepresentativePersonId = holder
            });
            db.Add(new PersonHouseholdLink { Id = Id(9, n), HouseholdId = home, PersonId = holder, RelationshipRaw = "本人" });
            var occupied = n % 5 != 0;
            var code = $"東-A-{n:D4}";
            db.Add(new BurialSpace
            {
                Id = Space(n), BurialSiteId = Site, NumberingScopeNodeId = Root, CodeRaw = code, CodeKey = SearchText.Normalize(code),
                UsageStatus = occupied ? UsageStatus.InUse : UsageStatus.Vacant, CheckStatus = VerificationStatus.Confirmed,
                CheckedByUserId = admin, CheckedAtUtc = Epoch
            });
            if (occupied)
                db.Add(new BurialRight { Id = Id(10, n), BurialSpaceId = Space(n), HouseholdId = home, HolderPersonId = holder });
            for (var i = n * 5; i < (n + 1) * 5; i++)
            {
                var person = Id(11, i);
                var secular = $"{name} 故人{i % 5}";
                var dharma = $"架空院第{i:D5}信士";
                db.Add(new Person { Id = person, NameRaw = secular, SearchKey = SearchText.Normalize(secular) });
                db.Add(new DharmaNameRecord { Id = Id(12, i), PersonId = person, NameRaw = dharma, SearchKey = SearchText.Normalize(dharma) });
                db.Add(new DeceasedRecord
                {
                    Id = Record(i), PersonId = person, SecularNameRaw = secular, SecularSearchKey = SearchText.Normalize(secular),
                    DeathDate = i % 100 == 99 ? new() { RawText = "不詳" } : new()
                    {
                        Precision = DatePrecision.FullDate, GregorianBasis = GregorianBasis.ExplicitGregorian, SourceCalendar = CalendarKind.Gregorian,
                        GregorianYear = 2025 - i % 50, Month = i % 12 + 1, Day = i % 28 + 1,
                        VerificationStatus = VerificationStatus.Confirmed, VerifiedByUserId = admin, VerifiedAtUtc = Epoch
                    }
                });
                db.Add(new DeceasedHouseholdLink { Id = Id(13, i), DeceasedRecordId = Record(i), HouseholdId = home });
                db.Add(new KinshipLink
                {
                    Id = Id(18, i), Kind = KinshipKind.ParentChild, FirstPersonId = person,
                    SecondPersonId = i % 5 < 2 ? holder : Id(11, n * 5 + (i % 5 - 2) / 2)
                });
                db.Add(new DeceasedPersonLink { Id = Id(14, i), DeceasedRecordId = Record(i), RelatedPersonId = holder });
                if (occupied)
                    db.Add(new IntermentRecord { Id = Id(15, i), BurialSpaceId = Space(n), DeceasedRecordId = Record(i) });
            }
            if (n % 100 == 99) Flush();
        }
        for (int i = 1; i < audits; i++)
        {
            db.Add(new AuditEvent
            {
                Id = Id(16, i), ActorKind = ActorKind.User, ActorUserId = admin, OperationId = Id(17, i),
                OccurredAtUtc = Epoch.AddMinutes(i - audits), EntityType = nameof(Household), EntityId = Id(7, i % households),
                Action = "Update", BeforeAfterJson = System.Text.Json.JsonSerializer.Serialize(new
                {
                    formatVersion = 1,
                    changes = new { before = new { AddressRaw = $"旧架空町{i}番地" }, after = new { AddressRaw = $"架空町{i % households}番地" } }
                })
            });
            if (i % 2000 == 0) Flush();
        }
        Flush();
        if (db.Set<Household>().Count() != households || db.Set<BurialSpace>().Count() != households ||
            db.Set<DeceasedRecord>().Count() != 5 * households || db.Set<AuditEvent>().Count() != audits)
            throw new InvalidDataException("Incomplete synthetic dataset");
        transaction.Commit();

        void Flush()
        {
            db.SaveChanges();
            db.ChangeTracker.Clear();
        }
    }

    private sealed class BackupClock : TimeProvider
    {
        public int Day { get; set; }
        public override DateTimeOffset GetUtcNow() => Epoch.AddDays(Day);
    }
}

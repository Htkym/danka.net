using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class WorkspaceUpgradeTests : IDisposable
{
    private const string Password = "Upgrade-Fixture-Password-Only!";
    private readonly string root = Path.Combine(Path.GetTempPath(), "Danka.NET.UpgradeTests", Guid.NewGuid().ToString("N"));
    private readonly PasswordCredentials passwords = new();
    private readonly DatasetKeys keys;
    private readonly WorkspacePointer pointer;
    private readonly string generation;
    private readonly Guid shapeId = Guid.NewGuid();
    private readonly Guid draftId = Guid.NewGuid();

    public WorkspaceUpgradeTests()
    {
        var created = KeyProtection.Create(Guid.NewGuid()); keys = created.Keys;
        pointer = new(1, Guid.NewGuid(), keys.DatasetId, Guid.NewGuid());
        generation = Path.Combine(root, "generations", pointer.GenerationId.ToString("N"));
        Directory.CreateDirectory(Path.Combine(generation, "assets"));
        WriteJson(Path.Combine(generation, "keyring.json"), created.KeyRing);
        WriteJson(Path.Combine(root, "workspace.json"), pointer);
    }

    private void CreateGeneration(int version)
    {
        using var connection = EncryptedSqlite.Open(Path.Combine(generation, "dataset.db"), keys.DatabaseKey, create: true);
        using var db = DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, version);
        db.CreateSchema();
        var profiles = SystemSchema.TemplateProfiles(version).Select(profile => profile.Key).ToHashSet();
        db.AddRange(GuideTemplateSettings.CreateDefaults().Where(t => profiles.Contains(t.TemplateId)));
        var admin = new AppUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", DisplayNameRaw = "架空管理者", Role = UserRole.Administrator };
        admin.CredentialHash = passwords.Hash(admin, Password);
        var site = new BurialSite { Id = Guid.NewGuid(), NameRaw = "架空墓地" };
        var node = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = site.Id, NameRaw = "全体", Kind = LocationKind.Root };
        var space = new BurialSpace { Id = Guid.NewGuid(), BurialSiteId = site.Id, NumberingScopeNodeId = node.Id, CodeRaw = "一", CodeKey = "一" };
        var map = new MapDocument { Id = Guid.NewGuid(), BurialSiteId = site.Id, InternalNameRaw = "架空図" };
        var draft = new MapRevision { Id = draftId, MapDocumentId = map.Id, Version = 1, CanvasWidth = 100, CanvasHeight = 100 };
        var shape = new MapShape { MapRevisionId = draftId, ShapeId = shapeId, BurialSpaceId = space.Id, Width = 10, Height = 10 };
        db.AddRange(admin, site, node, space, map, draft, shape,
            new Person { Id = Guid.NewGuid(), NameRaw = "髙﨑辻\U000E0100", SearchKey = version < 3 ? "" : "高崎辻\U000E0100\n", BirthDate = new HistoricalDate { RawText = "旧暦某月" } },
            new DatasetMetadata { DatasetId = keys.DatasetId, SchemaVersion = version, SearchNormalizationVersion = version < 3 ? 1 : 2, TempleNameRaw = "架空寺院", ContentChangeSequence = 1 },
            new ProtectionSettings { Id = Guid.NewGuid(), RecoveryKeyId = keys.KeyId });
        if (version == 4)
        {
            var home = new Household { Id = Guid.NewGuid(), DisplayNameRaw = "髙﨑家", SearchKey = "高崎家\nキュウヨミ", HouseholdCode = "Ａ-１２" };
            var audit = new AuditEvent
            {
                Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = admin.Id, OperationId = Guid.NewGuid(),
                EntityType = nameof(Household), EntityId = home.Id, Action = "Update", BeforeAfterJson = """{"before":"甲","after":"乙"}"""
            };
            var rule = new MemorialRuleSet
            {
                Id = Guid.NewGuid(), RuleSetCode = "custom", NameRaw = "独自", Version = 1, Status = RuleSetStatus.Confirmed,
                EffectiveFromTargetYear = 2020, ConfirmedByUserId = admin.Id, ConfirmedAtUtc = DateTimeOffset.UtcNow
            };
            db.AddRange(home, audit, rule,
                new Household { Id = Guid.NewGuid(), DisplayNameRaw = "山田家" },
                new BurialRight { Id = Guid.NewGuid(), BurialSpaceId = space.Id, HouseholdId = home.Id },
                new MapShape { MapRevisionId = draftId, ShapeId = Guid.NewGuid(), Width = 50, Height = 50 },
                new MemorialRuleItem { Id = Guid.NewGuid(), RuleSetId = rule.Id, ItemCode = "a", Label = "独自年忌", YearOffset = 7 },
                new DayScheduleRule { Id = Guid.NewGuid(), Version = 1, ObonMonth = 7, ObonDay = 13, ConfirmedByUserId = admin.Id,
                    ConfirmedAtUtc = DateTimeOffset.UtcNow, ConfirmationNoteRaw = "七月" });
            db.Entry(home).Property("ReadingRaw").CurrentValue = "きゅうよみ";
            db.Entry(audit).Property("Reason").CurrentValue = "過去の理由";
        }
        db.SaveChanges();
        var verification = new MapVerificationRecord { Id = Guid.NewGuid(), MapDocumentId = map.Id, SourceRevisionId = draftId, ShapeId = shapeId, BurialSpaceId = space.Id, ContentDigest = new('A', 64), Result = VerificationStatus.Confirmed, CheckedByUserId = admin.Id, CheckedAtUtc = DateTimeOffset.UtcNow };
        db.Add(verification); db.SaveChanges();
        shape.VerificationRecordId = verification.Id; db.SaveChanges();
        WriteJson(Path.Combine(generation, "generation.json"), new GenerationManifest(1, keys.DatasetId, keys.KeyId, pointer.GenerationId, version, EncryptedSqlite.CryptoProfile));
    }

    [Theory, Trait("Acceptance", "T-SAFE-11"), Trait("Acceptance", "T-SAFE-14"), Trait("Acceptance", "T-ARC-02")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task UpgradePreservesOriginalsAndHistoryWhileAllowingDraftShapeRemoval(int version)
    {
        CreateGeneration(version);
        var bootstrap = new WorkspaceBootstrap(passwords);
        Assert.Equal("WORKSPACE_UPGRADE_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask())).Code);
        using var original = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, null, version).OpenContext();
        var templates = original.Set<GuideTemplateSettings>().AsNoTracking().ToArray();
        var person = original.Set<Person>().AsNoTracking().Single();
        var evidence = original.Set<MapVerificationRecord>().AsNoTracking().Single();
        using (var upgraded = await bootstrap.UpgradeAsync(root, "admin", Password))
        {
            Assert.Equal(pointer.DatasetId, upgraded.DatasetId); Assert.Equal(pointer.InstallationId, upgraded.InstallationId);
            Assert.NotEqual(pointer.GenerationId, upgraded.GenerationId);
            using var db = upgraded.Database.OpenContext();
            var upgradedTemplates = db.Set<GuideTemplateSettings>().ToDictionary(row => row.TemplateId);
            foreach (var previous in templates)
                Assert.Equal((previous.Id, previous.Revision), (upgradedTemplates[previous.TemplateId].Id, upgradedTemplates[previous.TemplateId].Revision));
            Assert.Equal("A4-landscape", upgradedTemplates["family-tree"].PageProfile);
            Assert.Equal("dynamic", upgradedTemplates["table-export"].PageProfile);
            Assert.Equal(4, db.Set<TableExportTemplate>().Count());
            Assert.Single(db.Set<MemorialRuleSet>());
            Assert.Equal(11, db.Set<MemorialRuleItem>().Count());
            Assert.Single(db.Set<DayScheduleRule>());
            Assert.Empty(db.Set<KinshipLink>());
            var copied = db.Set<Person>().Single();
            Assert.Equal(person.NameRaw, copied.NameRaw);
            Assert.Equal(person.Revision, copied.Revision);
            Assert.Equal(person.Id, copied.Id);
            Assert.Equal(person.BirthDate!.RawText, copied.BirthDate!.RawText);
            Assert.Equal("高崎辻\U000E0100\n", copied.SearchKey);
            Assert.Equal(JsonSerializer.Serialize(evidence), JsonSerializer.Serialize(db.Set<MapVerificationRecord>().Single()));
            Assert.Equal(DatasetMetadata.CurrentSchemaVersion, db.Set<DatasetMetadata>().Single().SchemaVersion);
            var oldReader = new EncryptedDatasetDatabase(Path.Combine(root, "generations", upgraded.GenerationId.ToString("N"), "dataset.db"), keys, null, version);
            Assert.Equal("DATASET_INVALID", Assert.Throws<UseCaseException>(() => oldReader.OpenContext()).Code);
            Assert.Single(db.Set<AuditEvent>().Where(value => value.Action == "UpgradeSchema"));
            _ = db.Set<MapRevision>().Single(value => value.Id == draftId);
            db.Remove(db.Set<MapShape>().Single(value => value.ShapeId == shapeId)); db.SaveChanges();
            Assert.Single(db.Set<MapVerificationRecord>());
        }
        Assert.Single(original.Set<MapShape>());
        Assert.Equal(version, original.Set<DatasetMetadata>().Single().SchemaVersion);
        using var reopened = await bootstrap.OpenAsync(root);
        using var final = reopened.Database.OpenContext();
        Assert.Empty(final.Set<MapShape>()); Assert.Single(final.Set<MapVerificationRecord>());
        Assert.True(File.Exists(Path.Combine(root, "workspace.previous-" + reopened.GenerationId.ToString("N") + ".json")));
    }

    [Fact]
    public async Task Alpha1UpgradeReindexesHouseholdsAndPreservesCustomRulesAndHistory()
    {
        CreateGeneration(4);
        using var upgraded = await new WorkspaceBootstrap(passwords).UpgradeAsync(root, "admin", Password);
        using var db = upgraded.Database.OpenContext();
        var home = db.Set<Household>().Single(h => h.HouseholdCode != null);
        Assert.Equal("Ａ-１２", home.HouseholdCode);
        Assert.Equal(GraveStatus.HasGrave, home.GraveStatus);
        Assert.Equal(GraveStatus.Unknown, db.Set<Household>().Single(h => h.HouseholdCode == null).GraveStatus);
        Assert.Null(home.MaintenanceFeeYen);
        Assert.Null(home.BuddhaCountOverride);
        Assert.Contains(home.Id, SearchIndex.Matches(db, "A12", "Household"));
        Assert.Empty(SearchIndex.Matches(db, "キュウヨミ", "Household"));
        Assert.Equal("""{"before":"甲","after":"乙"}""", db.Set<AuditEvent>().Single(a => a.Action == "Update").BeforeAfterJson);
        Assert.Equal(MapShapeRole.Structure, db.Set<MapShape>().Single(s => s.BurialSpaceId == null).Role);
        Assert.Equal(MapShapeRole.Slot, db.Set<MapShape>().Single(s => s.ShapeId == shapeId).Role);
        Assert.Equal("独自年忌", db.Set<MemorialRuleItem>().Single().Label);
        Assert.Equal(7, db.Set<DayScheduleRule>().Single().ObonMonth);
        Assert.Equal(4, db.Set<TableExportTemplate>().Count());
        home.SearchKey = "変更後";
        db.SaveChanges();
        Assert.Contains(home.Id, SearchIndex.Matches(db, "変更後", "Household"));
        Assert.Empty(SearchIndex.Matches(db, "A12", "Household"));
        using var old = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, null, 4).OpenContext();
        Assert.Equal("きゅうよみ", old.Set<Household>().Where(h => h.Id == home.Id).Select(h => EF.Property<string>(h, "ReadingRaw")).Single());
        Assert.Equal("過去の理由", old.Set<AuditEvent>().Where(a => a.Action == "Update").Select(a => EF.Property<string>(a, "Reason")).Single());
    }

    [Fact, Trait("Acceptance", "T-SAFE-11"), Trait("Acceptance", "T-SAFE-14")]
    public async Task BadCredentialsAndInvalidAssetsNeverReplaceTheOriginalGeneration()
    {
        CreateGeneration(1);
        var bootstrap = new WorkspaceBootstrap(passwords);
        var before = await File.ReadAllBytesAsync(Path.Combine(root, "workspace.json"));
        Assert.Equal("UPGRADE_AUTH_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.UpgradeAsync(root, "admin", "incorrect").AsTask())).Code);
        using (var db = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, null, 1).OpenContext())
            Assert.Equal(1, db.Set<AppUser>().Single().FailedAttemptCount);
        await File.WriteAllTextAsync(Path.Combine(generation, "assets", "unexpected.txt"), "keep this original");
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.UpgradeAsync(root, "admin", Password).AsTask());
        Assert.Equal(before, await File.ReadAllBytesAsync(Path.Combine(root, "workspace.json")));
        Assert.Equal("keep this original", await File.ReadAllTextAsync(Path.Combine(generation, "assets", "unexpected.txt")));
        Assert.Single(Directory.GetDirectories(Path.Combine(root, "generations")));
        Assert.Empty(Directory.GetFiles(root, "workspace.pending-*.json"));
    }

    private static void WriteJson<T>(string path, T value) => File.WriteAllText(path, JsonSerializer.Serialize(value));
    public void Dispose() { keys.Dispose(); Directory.Delete(root, recursive: true); }
}

using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Dates;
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
        if (version == 3)
        {
            Assert.Equal("69EE6A1857F207BFECEF590990FA60114CA23C4B4223DB7BC1D33FEA38A45272", DatasetSchemaValidator.Fingerprint(connection));
            db.AddRange(GuideTemplateSettings.CreateDefaults().Where(t => t.TemplateId is not ("visitor-guide" or "family-tree")));
        }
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
            new ProtectionSettings { Id = Guid.NewGuid(), RecoveryKeyId = keys.KeyId }, new GuideTemplateSettings { Id = Guid.NewGuid() });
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

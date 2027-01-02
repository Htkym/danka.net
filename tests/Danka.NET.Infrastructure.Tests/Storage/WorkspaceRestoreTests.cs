using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed partial class WorkspaceRestoreTests
{
    private const string SourcePassword = "Restore-Source-Password-Only!";
    private const string ReplacementPassword = "Restore-Replacement-Password-Only!";
    private const string ExistingPassword = "Restore-Existing-Password-Only!";

    [Theory, Trait("Acceptance", "T-SAFE-08"), Trait("Acceptance", "T-SAFE-09")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackupAndPortableArchivesRestoreThroughTheWorkspaceLifecycle(bool portable)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var sourceInventory = await fixture.InventoryAsync();
        var sourceKeys = await fixture.RowKeysAsync();
        var sourceRevisions = await fixture.EntityRevisionsAsync();
        Assert.Equal(36, sourceInventory.Length);
        Assert.All(sourceInventory, table => Assert.True(table.Rows > 0, table.Table));
        var archive = await fixture.CreateArchiveAsync(portable);
        var target = Path.Combine(fixture.Root, portable ? "portable-target" : "backup-target");
        Directory.CreateDirectory(target);
        await using var restored = RestoreFixture.CreateManager();
        var sourceIdentity = await fixture.Manager.UseWorkspaceAsync((workspace, _) =>
            ValueTask.FromResult((workspace.DatasetId, workspace.Keys.KeyId)), default);

        var result = await restored.RestoreAsync(target, new(archive, fixture.RecoveryCode, "admin", ReplacementPassword), confirmRecoveryCode: ConfirmRecoveryCode);
        Assert.Equal(portable, result.RecoveryCode != fixture.RecoveryCode);
        Assert.Equal(portable, result.RecoveryCodeAcknowledged);

        var state = await restored.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            var household = await db.Set<Household>().SingleAsync(value => value.Id == fixture.HouseholdId, token);
            var person = await db.Set<Person>().SingleAsync(value => value.Id == fixture.PersonId, token);
            var link = await db.Set<PersonHouseholdLink>().SingleAsync(value => value.Id == fixture.LinkId, token);
            var descriptor = await db.Set<AssetDescriptor>().SingleAsync(value => value.Id == fixture.Asset.AssetId, token);
            var asset = await new EncryptedAssetStore(Path.Combine(workspace.GenerationDirectory, "assets"), workspace.Keys).ReadAsync(
                new StoredAsset(descriptor.Id, descriptor.KeyId, descriptor.CryptoProfileId, descriptor.PlaintextLength, descriptor.StoredLength,
                    descriptor.PlaintextSha256, descriptor.CiphertextSha256), token);
            return new RestoredState(workspace.DatasetId, workspace.Keys.KeyId, household.Id, household.DisplayNameRaw, household.Revision,
                person.Id, person.NoteRaw, link.PersonId, link.HouseholdId, descriptor.Id, asset,
                await db.Set<AuditEvent>().Select(value => value.Action).ToArrayAsync(token));
        }, default);

        try
        {
            Assert.Equal(sourceIdentity.DatasetId, state.DatasetId);
            Assert.Equal(!portable, sourceIdentity.KeyId == state.KeyId);
            Assert.Equal(fixture.HouseholdId, state.HouseholdId);
            Assert.Equal(RestoreFixture.HouseholdName, state.HouseholdName);
            Assert.Equal(1, state.HouseholdRevision);
            Assert.Equal(fixture.PersonId, state.PersonId);
            Assert.Equal(RestoreFixture.PersonNote, state.PersonNote);
            Assert.Equal(fixture.PersonId, state.LinkPersonId);
            Assert.Equal(fixture.HouseholdId, state.LinkHouseholdId);
            Assert.Equal(fixture.Asset.AssetId, state.AssetId);
            Assert.Equal(RestoreFixture.AssetBytes, state.AssetBytes);
            Assert.Contains("CreateWorkspace", state.AuditActions);
            Assert.Contains(portable ? "ImportPortable" : "RestoreBackup", state.AuditActions);
        }
        finally { CryptographicOperations.ZeroMemory(state.AssetBytes); }
        await AssertFullScenarioAsync(restored, fixture, sourceInventory, sourceKeys, sourceRevisions, portable);
    }

    [Theory]
    [InlineData("deleted-person")]
    [InlineData("kinship-cycle")]
    [InlineData("misplaced-tablet")]
    [InlineData("invalid-template")]
    public async Task RestoreRejectsInvalidRelationshipsAndTemplatesBeforePublishing(string failure)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        await fixture.Manager.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            if (failure == "deleted-person")
            {
                var person = await db.Set<Person>().SingleAsync(p => p.Id == fixture.RelatedPersonId, token);
                person.IsDeleted = true;
                person.DeletedByUserId = await db.Set<AppUser>().Select(user => user.Id).SingleAsync(token);
                person.DeletedAtUtc = DateTimeOffset.UtcNow;
                person.DeleteReason = "不整合の確認";
            }
            else if (failure == "misplaced-tablet")
                (await db.Set<MemorialTabletRecord>().SingleAsync(token)).BurialSpaceId = fixture.SpaceId;
            else if (failure == "invalid-template")
                (await db.Set<TableExportTemplate>().FirstAsync(token)).DefinitionJson = "{}";
            else db.Add(new KinshipLink { Id = Guid.NewGuid(), FirstPersonId = fixture.RelatedPersonId, SecondPersonId = fixture.PersonId });
            return await db.SaveChangesAsync(token);
        }, default);
        var archive = await fixture.CreateArchiveAsync(portable: true);
        var target = Directory.CreateDirectory(Path.Combine(fixture.Root, "invalid-archive")).FullName;
        var setup = new WorkspaceRestoreSetup(archive, fixture.RecoveryCode, "admin", ReplacementPassword);
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        var error = await Assert.ThrowsAsync<UseCaseException>(() =>
            bootstrap.RestoreAsync(target, setup, confirmRecoveryCode: ConfirmRecoveryCode).AsTask());
        Assert.Equal(failure == "invalid-template" ? "TABLE_TEMPLATE_INVALID" : "WORKSPACE_RESTORE_FAILED", error.Code);
        Assert.False(File.Exists(Path.Combine(target, "workspace.json")));
    }

    [Theory, Trait("Acceptance", "T-SAFE-10")]
    [InlineData("wrong-recovery")]
    [InlineData("corrupt")]
    [InlineData("unknown-entry")]
    [InlineData("cancelled")]
    public async Task InvalidOrCancelledRestoreKeepsTheCurrentGeneration(string failure)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: true);
        var target = Path.Combine(fixture.Root, "protected-target");
        var passwords = new PasswordCredentials();
        var bootstrap = new WorkspaceBootstrap(passwords);
        Directory.CreateDirectory(target);
        string generation;
        var existing = await bootstrap.CreateAsync(target, new("置換前", true, "existing", "既存管理者", ExistingPassword));
        using (existing.Workspace) generation = existing.Workspace.GenerationDirectory;
        var pointer = await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json"));
        var setup = new WorkspaceRestoreSetup(archive, failure == "wrong-recovery" ? "incorrect recovery code" : fixture.RecoveryCode,
            "admin", ReplacementPassword, ReplaceExisting: true, ExistingAdministratorLogin: "existing", ExistingAdministratorPassword: ExistingPassword);
        CancellationToken token = default;
        CancellationTokenSource? cancellation = null;
        if (failure == "corrupt") archive = await fixture.CreateCorruptArchiveAsync(archive);
        if (failure == "unknown-entry") archive = await fixture.CreateArchiveWithUnknownEntryAsync(archive);
        if (failure == "cancelled") { cancellation = new(); cancellation.Cancel(); token = cancellation.Token; }
        try
        {
            setup = setup with { ArchivePath = archive };
            await Assert.ThrowsAnyAsync<Exception>(() => bootstrap.RestoreAsync(target, setup, token, ConfirmRecoveryCode).AsTask());
        }
        finally { cancellation?.Dispose(); }

        Assert.Equal(pointer, await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json")));
        Assert.True(Directory.Exists(generation));
        Assert.Single(Directory.GetDirectories(Path.Combine(target, "generations")));
        Assert.Empty(Directory.GetFiles(target, "workspace.pending-*.json"));
    }

    [Fact, Trait("Acceptance", "T-SAFE-11")]
    public async Task ReplacementRequiresTheCurrentAdministratorAndPreservesTheOldGeneration()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: true);
        var target = Path.Combine(fixture.Root, "replace-target");
        var passwords = new PasswordCredentials();
        var bootstrap = new WorkspaceBootstrap(passwords);
        Directory.CreateDirectory(target);
        string oldGeneration;
        var existing = await bootstrap.CreateAsync(target, new("置換前", true, "existing", "既存管理者", ExistingPassword));
        using (existing.Workspace) oldGeneration = existing.Workspace.GenerationDirectory;
        var pointer = await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json"));
        var setup = new WorkspaceRestoreSetup(archive, fixture.RecoveryCode, "admin", ReplacementPassword,
            ReplaceExisting: true, ExistingAdministratorLogin: "existing", ExistingAdministratorPassword: "incorrect");

        Assert.Equal("RESTORE_AUTH_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.RestoreAsync(target, setup, confirmRecoveryCode: ConfirmRecoveryCode).AsTask())).Code);
        Assert.Equal(pointer, await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json")));

        var restored = await bootstrap.RestoreAsync(target, setup with { ExistingAdministratorPassword = ExistingPassword }, confirmRecoveryCode: ConfirmRecoveryCode);
        using var restoredWorkspace = restored.Workspace;
        Assert.NotEqual(oldGeneration, restored.Workspace.GenerationDirectory);
        Assert.True(Directory.Exists(oldGeneration));
        Assert.True(File.Exists(Path.Combine(target, "workspace.previous-" + restored.Workspace.GenerationId.ToString("N") + ".json")));
        using var gateway = new SqliteAuthenticationGateway(restored.Workspace.Database, passwords);
        var administrator = await gateway.AuthenticateAsync("admin", ReplacementPassword, default);
        Assert.NotNull(administrator);
        Assert.Equal(UserRole.Administrator, administrator!.Role);
    }

    [Fact]
    public async Task CancellationImmediatelyAfterPublicationStillReturnsTheNewRecoveryCode()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: true);
        var target = Path.Combine(fixture.Root, "commit-target"); Directory.CreateDirectory(target);
        using var cancellation = new CancellationTokenSource();
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        var restored = await bootstrap.RestoreCoreAsync(target, new(archive, fixture.RecoveryCode, "admin", ReplacementPassword),
            (_, _, publish) => { publish(); cancellation.Cancel(); }, cancellation.Token, ConfirmRecoveryCode);
        using var workspace = restored.Workspace;
        Assert.True(cancellation.IsCancellationRequested);
        Assert.NotEqual(fixture.RecoveryCode, restored.RecoveryCode);
        var ring = System.Text.Json.JsonSerializer.Deserialize<WrappedKeyRing>(await File.ReadAllTextAsync(Path.Combine(workspace.GenerationDirectory, "keyring.json")))!;
        using var keys = KeyProtection.UnlockRecovery(ring, restored.RecoveryCode);
        Assert.Equal(workspace.Keys.KeyId, keys.KeyId);
    }

    private static ValueTask<bool> ConfirmRecoveryCode(string code, CancellationToken token) => ValueTask.FromResult(true);

    private sealed record RestoredState(Guid DatasetId, Guid KeyId, Guid HouseholdId, string HouseholdName, long HouseholdRevision,
        Guid PersonId, string? PersonNote, Guid LinkPersonId, Guid LinkHouseholdId, Guid AssetId, byte[] AssetBytes, string[] AuditActions);

    private static async Task AssertFullScenarioAsync(LocalWorkspaceManager restored, RestoreFixture fixture,
        IReadOnlyList<PortableTableInventory> sourceInventory, IReadOnlyDictionary<string, string[]> sourceKeys,
        IReadOnlyDictionary<string, string[]> sourceRevisions, bool portable)
    {
        await restored.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            var inventory = await PortableTableCodec.InspectAsync(connection, token);
            var keys = await RowKeysAsync(connection, token);
            var entityRevisions = await EntityRevisionsAsync(connection, token);
            foreach (var source in sourceInventory)
            {
                var actual = Assert.Single(inventory, table => table.Table == source.Table);
                Assert.True(actual.Rows > 0, actual.Table);
                Assert.Equal(source.Rows + (source.Table is nameof(AuditEvent) or nameof(MaintenanceRun) ? 1 : 0), actual.Rows);
                if (source.Table is nameof(AuditEvent) or nameof(MaintenanceRun)) Assert.All(sourceKeys[source.Table], key => Assert.Contains(key, keys[source.Table]));
                else Assert.Equal(sourceKeys[source.Table], keys[source.Table]);
            }
            foreach (var source in sourceRevisions)
                if (source.Key is not (nameof(AppUser) or nameof(ProtectionSettings) or nameof(MaintenanceRun)))
                    Assert.Equal(source.Value, entityRevisions[source.Key]);

            var kinship = await db.Set<KinshipLink>().SingleAsync(token);
            Assert.Equal((fixture.PersonId, fixture.RelatedPersonId, KinshipKind.ParentChild, LineageKind.Adopted),
                (kinship.FirstPersonId, kinship.SecondPersonId, kinship.Kind, kinship.LineageKind));
            Assert.Equal(("養女", 3, "寺務用の続柄備考"), (kinship.RelationLabelRaw, kinship.SortOrder, kinship.NoteRaw));
            var schedule = await db.Set<DayScheduleRule>().SingleAsync(token);
            Assert.Equal((true, 7, 13, true), (schedule.IncludeDeathDay, schedule.ObonMonth, schedule.ObonDay, schedule.ObonAfterFortyNine));
            var batch = await db.Set<CsvImportBatch>().SingleAsync(token);
            var imported = await db.Set<Household>().SingleAsync(h => h.Id == fixture.HouseholdId, token);
            Assert.Equal(batch.Id, imported.ImportBatchId);
            Assert.Equal(("Ａ-001", "A-001"), (imported.HouseholdCode, imported.HouseholdCodeKey));
            Assert.Equal((12500, GraveStatus.HasGrave, 8), (imported.MaintenanceFeeYen, imported.GraveStatus, imported.BuddhaCountOverride));
            var tablet = await db.Set<MemorialTabletRecord>().SingleAsync(token);
            Assert.Equal((fixture.HouseholdId, fixture.DeceasedId, "先祖代々之霊位", "位牌の備考"),
                (tablet.HouseholdId, tablet.DeceasedRecordId, tablet.InscriptionRaw, tablet.NoteRaw));
            Assert.Equal(BurialSpaceKind.MemorialTabletSlot, (await db.Set<BurialSpace>().SingleAsync(s => s.Id == tablet.BurialSpaceId, token)).Kind);
            var annual = await db.Set<TableExportTemplate>().SingleAsync(t => t.BuiltInKey == "nenkaibyou", token);
            Assert.Equal(annual.DefinitionJson, (await db.Set<TableExportTemplate>().SingleAsync(t => t.BuiltInKey == null, token)).DefinitionJson);
            var deceased = await db.Set<DeceasedRecord>().SingleAsync(value => value.Id == fixture.DeceasedId, token);
            Assert.Equal(fixture.PersonId, deceased.PersonId);
            Assert.Equal("旧暦の原文", deceased.DeathDate.RawText);
            Assert.Equal(fixture.HouseholdId, (await db.Set<DeceasedHouseholdLink>().SingleAsync(value => value.Id == fixture.DeceasedHouseholdLinkId, token)).HouseholdId);
            Assert.Equal(fixture.RelatedPersonId, (await db.Set<DeceasedPersonLink>().SingleAsync(value => value.Id == fixture.DeceasedPersonLinkId, token)).RelatedPersonId);
            Assert.Equal(fixture.PersonId, (await db.Set<PersonSearchAlias>().SingleAsync(value => value.Id == fixture.AliasId, token)).PersonId);
            var name = await db.Set<DharmaNameRecord>().SingleAsync(value => value.Id == fixture.DharmaNameId, token);
            Assert.Equal(fixture.PersonId, name.PersonId);
            Assert.Equal(fixture.PriorNameId, name.CorrectionOfId);
            Assert.Equal("改訂の原文", name.ChangeReasonRaw);
            var original = await db.Set<DharmaNameRecord>().SingleAsync(value => value.Id == fixture.PriorNameId, token);
            Assert.Equal(DharmaNameKind.Jugo, original.Kind);
            Assert.Equal(CurrentRecordStatus.Historical, original.Status);
            Assert.Equal("授与日の原文", original.GrantedOn!.RawText);
            Assert.Equal("授与の備考", original.NoteRaw);
            Assert.Equal(fixture.RuleSetId, (await db.Set<MemorialRuleItem>().SingleAsync(value => value.Id == fixture.RuleItemId, token)).RuleSetId);
            var right = await db.Set<BurialRight>().SingleAsync(value => value.Id == fixture.BurialRightId, token);
            Assert.Equal(fixture.SpaceId, right.BurialSpaceId);
            Assert.Equal(EntryKind.Succession, right.EntryKind);
            var predecessor = await db.Set<BurialRight>().SingleAsync(value => value.Id == right.PredecessorId, token);
            Assert.Equal(CurrentRecordStatus.Historical, predecessor.Status);
            Assert.Equal(right.KnownSince, predecessor.EndedOn);
            Assert.Equal(fixture.DeceasedId, (await db.Set<IntermentRecord>().SingleAsync(value => value.Id == fixture.IntermentId, token)).DeceasedRecordId);

            var document = await db.Set<MapDocument>().SingleAsync(value => value.Id == fixture.MapDocumentId, token);
            Assert.Equal(fixture.PublishedRevisionId, document.PublishedRevisionId);
            var revisions = await db.Set<MapRevision>().Where(value => value.MapDocumentId == fixture.MapDocumentId).OrderBy(value => value.Version).ToArrayAsync(token);
            Assert.Collection(revisions,
                value => Assert.Equal((fixture.SupersededRevisionId, MapRevisionStatus.Superseded), (value.Id, value.Status)),
                value => Assert.Equal((fixture.PublishedRevisionId, MapRevisionStatus.Published), (value.Id, value.Status)),
                value => Assert.Equal((fixture.DraftRevisionId, MapRevisionStatus.Draft), (value.Id, value.Status)));
            var shape = await db.Set<MapShape>().SingleAsync(value => value.MapRevisionId == fixture.PublishedRevisionId && value.ShapeId == fixture.PublishedShapeId, token);
            Assert.Equal(fixture.VerificationId, shape.VerificationRecordId);
            var draft = await db.Set<MapShape>().SingleAsync(value => value.MapRevisionId == fixture.DraftRevisionId && value.Role == MapShapeRole.Slot, token);
            Assert.Equal(30, draft.RotationDegrees);
            Assert.Equal(new MapPoint(0.5, 0.5), draft.Polygon!.Vertices[2]);
            var frame = await db.Set<MapShape>().SingleAsync(value => value.Role == MapShapeRole.Structure, token);
            Assert.Equal(("東区", MapShapeStyle.AreaZone, true), (frame.LabelRaw, frame.StylePreset, frame.IsLocked));
            Assert.Equal((await db.Set<BurialSpace>().SingleAsync(s => s.Id == fixture.SpaceId, token)).NumberingScopeNodeId, frame.LocationNodeId);
            var marker = await db.Set<MapFacility>().SingleAsync(token);
            Assert.Equal("石段", marker.LabelRaw);
            Assert.Equal((fixture.DraftRevisionId, FacilityKind.Stairs, 63d, 27d), (marker.MapRevisionId, marker.Kind, marker.X, marker.Y));
            var verification = await db.Set<MapVerificationRecord>().SingleAsync(value => value.Id == fixture.VerificationId, token);
            Assert.Equal((fixture.MapDocumentId, fixture.PublishedRevisionId, fixture.SpaceId), (verification.MapDocumentId, verification.SourceRevisionId, verification.BurialSpaceId));
            var approval = await db.Set<VisitorBackgroundApproval>().SingleAsync(value => value.Id == fixture.ApprovalId, token);
            Assert.Equal((fixture.MapDocumentId, fixture.VisitorAsset.AssetId), (approval.MapDocumentId, approval.AssetId));
            Assert.Equal(fixture.TemplateAsset.AssetId, (await db.Set<GuideTemplateResource>().SingleAsync(token)).AssetId);
            Assert.Equal(fixture.ReceiptOperationId, (await db.Set<OperationReceipt>().SingleAsync(token)).OperationId);
            Assert.Contains(await db.Set<AuditEvent>().Select(value => value.Id).ToArrayAsync(token), value => value == fixture.AuditId);
            var maintenance = await db.Set<MaintenanceRun>().SingleAsync(value => value.Id == fixture.MaintenanceId, token);
            Assert.Equal(MaintenanceStatus.Interrupted, maintenance.Status);

            foreach (var expected in fixture.Assets)
            {
                var descriptor = await db.Set<AssetDescriptor>().SingleAsync(value => value.Id == expected.Asset.AssetId, token);
                Assert.Equal(expected.Asset.AssetId, descriptor.Id);
                var bytes = await new EncryptedAssetStore(Path.Combine(workspace.GenerationDirectory, "assets"), workspace.Keys).ReadAsync(
                    new StoredAsset(descriptor.Id, descriptor.KeyId, descriptor.CryptoProfileId, descriptor.PlaintextLength, descriptor.StoredLength,
                        descriptor.PlaintextSha256, descriptor.CiphertextSha256), token);
                try { Assert.Equal(expected.Plaintext, bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            Assert.Equal(portable, workspace.Keys.KeyId != fixture.SourceKeyId);
            return true;
        }, default);
    }

    private static async Task<IReadOnlyDictionary<string, string[]>> RowKeysAsync(SqliteConnection connection, CancellationToken token)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var table in PortableTableCodec.Tables)
        {
            using var schema = connection.CreateCommand();
            schema.CommandText = "PRAGMA table_info(\"" + table + "\")";
            var columns = new List<(int Order, string Name)>();
            using (var reader = await schema.ExecuteReaderAsync(token))
                while (await reader.ReadAsync(token)) if (reader.GetInt64(5) != 0) columns.Add(((int)reader.GetInt64(5), reader.GetString(1)));
            using var rows = connection.CreateCommand();
            rows.CommandText = "SELECT " + string.Join(",", columns.OrderBy(value => value.Order).Select(value => "\"" + value.Name + "\"")) + " FROM \"" + table + "\"";
            var keys = new List<string>();
            using var values = await rows.ExecuteReaderAsync(token);
            while (await values.ReadAsync(token))
                keys.Add(string.Join("|", Enumerable.Range(0, columns.Count).Select(index => Convert.ToString(values.GetValue(index), System.Globalization.CultureInfo.InvariantCulture)!)));
            result.Add(table, keys.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        }
        return result;
    }

    private static async Task<IReadOnlyDictionary<string, string[]>> EntityRevisionsAsync(SqliteConnection connection, CancellationToken token)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var table in PortableTableCodec.Tables)
        {
            using var schema = connection.CreateCommand();
            schema.CommandText = "PRAGMA table_info(\"" + table + "\")";
            var columns = new HashSet<string>(StringComparer.Ordinal);
            using (var columnReader = await schema.ExecuteReaderAsync(token)) while (await columnReader.ReadAsync(token)) columns.Add(columnReader.GetString(1));
            if (!columns.Contains("Id") || !columns.Contains("Revision")) continue;
            using var rows = connection.CreateCommand();
            rows.CommandText = "SELECT \"Id\",\"Revision\" FROM \"" + table + "\"";
            var values = new List<string>();
            using var reader = await rows.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) values.Add(reader.GetString(0) + "|" + reader.GetInt64(1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            result.Add(table, values.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        }
        return result;
    }

    private sealed class RestoreFixture : IAsyncDisposable
    {
        internal const string HouseholdName = "復旧対象世帯\U000E0100";
        internal const string PersonNote = "CredentialHash is ordinary business note text.";
        internal static readonly byte[] AssetBytes = "restore fixture private asset"u8.ToArray();
        private static readonly byte[] InternalAssetBytes = "restore fixture internal map"u8.ToArray();
        private static readonly byte[] VisitorAssetBytes = "restore fixture visitor map"u8.ToArray();
        private static readonly byte[] TemplateAssetBytes = "restore fixture template font"u8.ToArray();
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "Danka.NET.RestoreTests", Guid.NewGuid().ToString("N"));
        internal LocalWorkspaceManager Manager { get; }
        internal AuthenticationSession Session { get; }
        internal string RecoveryCode { get; private set; } = string.Empty;
        internal Guid HouseholdId { get; } = Guid.NewGuid();
        internal Guid PersonId { get; } = Guid.NewGuid();
        internal Guid RelatedPersonId { get; } = Guid.NewGuid();
        internal Guid LinkId { get; } = Guid.NewGuid();
        internal Guid AliasId { get; } = Guid.NewGuid();
        internal Guid DeceasedId { get; } = Guid.NewGuid();
        internal Guid DeceasedHouseholdLinkId { get; } = Guid.NewGuid();
        internal Guid DeceasedPersonLinkId { get; } = Guid.NewGuid();
        internal Guid DharmaNameId { get; } = Guid.NewGuid();
        internal Guid PriorNameId { get; } = Guid.NewGuid();
        internal Guid RuleSetId { get; } = Guid.NewGuid();
        internal Guid RuleItemId { get; } = Guid.NewGuid();
        internal Guid SpaceId { get; } = Guid.NewGuid();
        internal Guid BurialRightId { get; } = Guid.NewGuid();
        private Guid PredecessorId { get; } = Guid.NewGuid();
        internal Guid IntermentId { get; } = Guid.NewGuid();
        internal Guid MapDocumentId { get; } = Guid.NewGuid();
        internal Guid SupersededRevisionId { get; } = Guid.NewGuid();
        internal Guid PublishedRevisionId { get; } = Guid.NewGuid();
        internal Guid DraftRevisionId { get; } = Guid.NewGuid();
        internal Guid PublishedShapeId { get; } = Guid.NewGuid();
        internal Guid VerificationId { get; } = Guid.NewGuid();
        internal Guid ApprovalId { get; } = Guid.NewGuid();
        internal Guid AuditId { get; } = Guid.NewGuid();
        internal Guid ReceiptOperationId { get; } = Guid.NewGuid();
        internal Guid MaintenanceId { get; } = Guid.NewGuid();
        internal Guid SourceKeyId { get; private set; }
        internal StoredAsset Asset { get; private set; } = null!;
        internal StoredAsset InternalAsset { get; private set; } = null!;
        internal StoredAsset VisitorAsset { get; private set; } = null!;
        internal StoredAsset TemplateAsset { get; private set; } = null!;
        internal IReadOnlyList<FixtureAsset> Assets { get; private set; } = [];

        private RestoreFixture()
        {
            var passwords = new PasswordCredentials();
            Manager = new(new WorkspaceBootstrap(passwords), passwords);
            Session = new(Manager);
        }

        internal static LocalWorkspaceManager CreateManager()
        {
            var passwords = new PasswordCredentials();
            return new(new WorkspaceBootstrap(passwords), passwords);
        }

        internal static async Task<RestoreFixture> CreateAsync()
        {
            var fixture = new RestoreFixture();
            try
            {
                var source = Path.Combine(fixture.Root, "source");
                Directory.CreateDirectory(source);
                Directory.CreateDirectory(Path.Combine(fixture.Root, "archives"));
                var created = await fixture.Manager.CreateAsync(source, new("復旧元", true, "admin", "復旧元管理者", SourcePassword));
                fixture.RecoveryCode = created.RecoveryCode;
                await fixture.Session.SignInAsync("admin", SourcePassword);
                await fixture.SeedAsync();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }

        internal async Task<string> CreateArchiveAsync(bool portable)
        {
            var path = Path.Combine(Root, "archives", portable ? "source.dankaexport" : "source.dankabackup");
            // Freeze the exact seeded fixture; interactive maintenance history is covered by archive service tests.
            var writer = new WorkspaceArchiveWriter(Manager);
            await using var staged = portable ? await writer.StagePortableAsync(path, RecoveryCode, default) : await writer.StageBackupAsync(path, default);
            staged.Complete();
            return path;
        }

        internal ValueTask<PortableTableInventory[]> InventoryAsync() => Manager.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            return await PortableTableCodec.InspectAsync((SqliteConnection)db.Database.GetDbConnection(), token);
        }, default);

        internal ValueTask<IReadOnlyDictionary<string, string[]>> RowKeysAsync() => Manager.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            return await WorkspaceRestoreTests.RowKeysAsync((SqliteConnection)db.Database.GetDbConnection(), token);
        }, default);

        internal ValueTask<IReadOnlyDictionary<string, string[]>> EntityRevisionsAsync() => Manager.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            return await WorkspaceRestoreTests.EntityRevisionsAsync((SqliteConnection)db.Database.GetDbConnection(), token);
        }, default);

        internal async Task<string> CreateCorruptArchiveAsync(string archive)
        {
            var copy = Path.Combine(Root, "archives", "corrupt.dankaexport");
            var bytes = await File.ReadAllBytesAsync(archive);
            bytes[^1] ^= 1;
            await File.WriteAllBytesAsync(copy, bytes);
            CryptographicOperations.ZeroMemory(bytes);
            return copy;
        }

        internal async Task<string> CreateArchiveWithUnknownEntryAsync(string archive)
        {
            var copy = Path.Combine(Root, "archives", "unknown.dankaexport");
            await using var input = File.OpenRead(archive);
            var header = await ProtectedArchive.ReadHeaderAsync(input);
            var key = KeyProtection.UnwrapPortableKey(header.DatasetId, header.ArchiveId, header.WrappedKeyMaterial, RecoveryCode);
            byte[]? manifest = null;
            try
            {
                await ProtectedArchive.ReadAsync(input, header, key, async (name, content, token) =>
                {
                    if (name != "dataset.json") return;
                    await using var output = new MemoryStream();
                    await content.CopyToAsync(output, token);
                    manifest = output.ToArray();
                });
                await using var output = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await ProtectedArchive.WriteAsync(output, header, key,
                [
                    new ArchiveSourceEntry("dataset.json", (destination, token) => destination.WriteAsync(manifest!, token).AsTask()),
                    new ArchiveSourceEntry("unknown-entry.txt", (destination, token) => destination.WriteAsync("unexpected"u8.ToArray(), token).AsTask())
                ]);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                if (manifest is not null) CryptographicOperations.ZeroMemory(manifest);
            }
            return copy;
        }

        private async Task SeedAsync()
        {
            await Manager.UseWorkspaceAsync(async (workspace, token) =>
            {
                SourceKeyId = workspace.Keys.KeyId;
                var store = new EncryptedAssetStore(Path.Combine(workspace.GenerationDirectory, "assets"), workspace.Keys);
                Asset = await store.WriteAsync(Guid.NewGuid(), AssetBytes, token);
                InternalAsset = await store.WriteAsync(Guid.NewGuid(), InternalAssetBytes, token);
                VisitorAsset = await store.WriteAsync(Guid.NewGuid(), VisitorAssetBytes, token);
                TemplateAsset = await store.WriteAsync(Guid.NewGuid(), TemplateAssetBytes, token);
                Assets = [new(Asset, AssetBytes), new(InternalAsset, InternalAssetBytes), new(VisitorAsset, VisitorAssetBytes), new(TemplateAsset, TemplateAssetBytes)];
                await using var db = workspace.Database.OpenContext();
                var administrator = await db.Set<AppUser>().SingleAsync(token);
                var metadata = await db.Set<DatasetMetadata>().SingleAsync(token);
                var template = await db.Set<GuideTemplateSettings>().SingleAsync(value => value.TemplateId == "visitor-guide", token);
                var district = new BasicLookup { Id = Guid.NewGuid(), Kind = LookupKind.District, Code = "north", LabelRaw = "北地区" };
                var category = new BasicLookup { Id = Guid.NewGuid(), Kind = LookupKind.HouseholdCategory, Code = "member", LabelRaw = "檀家" };
                var schedule = await db.Set<DayScheduleRule>().SingleAsync(token);
                schedule.IncludeDeathDay = true;
                schedule.ObonMonth = 7;
                schedule.ObonDay = 13;
                schedule.ObonAfterFortyNine = true;
                var annual = await db.Set<TableExportTemplate>().SingleAsync(t => t.BuiltInKey == "nenkaibyou", token);
                db.Add(new TableExportTemplate { Id = Guid.NewGuid(), NameRaw = "寺院用年回表", DescriptionRaw = "寺務用", DefinitionJson = annual.DefinitionJson });
                var import = new CsvImportBatch { Id = Guid.NewGuid(), ApprovedByUserId = administrator.Id,
                    Kind = CsvImportKind.Household, EncodingName = "UTF-8", RowCount = 1, RecordCount = 1 };
                var household = new Household { Id = HouseholdId, ImportBatchId = import.Id, HouseholdCode = "Ａ-001", DisplayNameRaw = HouseholdName, SearchKey = HouseholdName,
                    MaintenanceFeeYen = 12500, GraveStatus = GraveStatus.HasGrave, BuddhaCountOverride = 8, DistrictId = district.Id, CategoryId = category.Id, NoteRaw = "原文世帯備考" };
                var person = new Person { Id = PersonId, NameRaw = "復旧対象者", SearchKey = "復旧対象者", NoteRaw = PersonNote,
                    BirthDate = ConfirmedDate(administrator.Id, "生年月日の原文") };
                var related = new Person { Id = RelatedPersonId, NameRaw = "関係者", SearchKey = "関係者" };
                var deceased = new DeceasedRecord { Id = DeceasedId, PersonId = PersonId, SecularNameRaw = "故人原名", SecularSearchKey = "故人原名",
                    DeathDate = ConfirmedDate(administrator.Id, "旧暦の原文"), NoteRaw = "故人の原文備考" };
                var site = new BurialSite { Id = Guid.NewGuid(), NameRaw = "復旧対象墓地", Kind = BurialSiteKind.Cemetery };
                var root = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = site.Id, Kind = LocationKind.Root, NameRaw = "全体" };
                var area = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = site.Id, ParentId = root.Id, Kind = LocationKind.Area, NameRaw = "東区", SortOrder = 1 };
                var succession = ConfirmedDate(administrator.Id, "使用開始原文");
                var space = new BurialSpace { Id = SpaceId, BurialSiteId = site.Id, NumberingScopeNodeId = area.Id, CodeRaw = "A-01", CodeKey = "A-01",
                    Kind = BurialSpaceKind.GravePlot, UsageStatus = UsageStatus.InUse, CheckStatus = VerificationStatus.Confirmed,
                    CheckedByUserId = administrator.Id, CheckedAtUtc = DateTimeOffset.UtcNow, RestrictionStatus = RestrictionStatus.None };
                var tabletSlot = new BurialSpace { Id = Guid.NewGuid(), BurialSiteId = site.Id, NumberingScopeNodeId = area.Id, CodeRaw = "T-01", CodeKey = "T-01",
                    Kind = BurialSpaceKind.MemorialTabletSlot, UsageStatus = UsageStatus.InUse };
                var original = Descriptor(Asset, AssetKind.OriginalImage, null, "原資料");
                var internalMap = Descriptor(InternalAsset, AssetKind.InternalMapImage, Asset.AssetId, "内部背景");
                var visitorMap = Descriptor(VisitorAsset, AssetKind.VisitorMapImage, Asset.AssetId, "公開背景");
                var templateAsset = Descriptor(TemplateAsset, AssetKind.TemplateResource, null, "字体資料");
                var supersededShape = Guid.NewGuid();
                var draftShape = Guid.NewGuid();
                var firstContent = Content(supersededShape, null);
                var publishedContent = Content(PublishedShapeId, null);
                var draftContent = Content(draftShape, null);
                var polygon = new MapPolygon([new(0, 0), new(1, 0), new(0.5, 0.5), new(0, 1)]);
                var marker = new MapMarkerDraft(Guid.NewGuid(), FacilityKind.Stairs, new(63, 27));
                draftContent = draftContent with
                {
                    Shapes = [draftContent.Shapes[0] with { RotationDegrees = 30, Polygon = polygon }],
                    Markers = [marker]
                };
                var document = new MapDocument { Id = MapDocumentId, BurialSiteId = site.Id, InternalNameRaw = "復旧対象図", Status = MapDocumentStatus.Active };
                var superseded = Revision(SupersededRevisionId, MapDocumentId, 1, MapRevisionStatus.Draft, null, firstContent, internalMap, visitorMap);
                var published = Revision(PublishedRevisionId, MapDocumentId, 2, MapRevisionStatus.Draft, SupersededRevisionId, publishedContent, internalMap, visitorMap);
                var draft = Revision(DraftRevisionId, MapDocumentId, 3, MapRevisionStatus.Draft, PublishedRevisionId, draftContent, internalMap, visitorMap);
                var approval = new VisitorBackgroundApproval
                {
                    Id = ApprovalId, MapDocumentId = MapDocumentId, AssetId = VisitorAsset.AssetId, PlaintextSha256 = VisitorAsset.PlaintextSha256,
                    PlacementDigest = MapContentDigest.VisitorPlacement(publishedContent.VisitorBackground!, VisitorAsset.PlaintextSha256, 100, 100),
                    Status = ApprovalStatus.Approved, ApprovedByUserId = administrator.Id, ApprovedAtUtc = DateTimeOffset.UtcNow, ReviewNoteRaw = "公開背景確認"
                };
                var verification = new MapVerificationRecord
                {
                    Id = VerificationId, MapDocumentId = MapDocumentId, SourceRevisionId = PublishedRevisionId, ShapeId = PublishedShapeId, BurialSpaceId = SpaceId,
                    ContentDigest = MapContentDigest.Evidence(publishedContent, publishedContent.Shapes.Single(), internalMap), Result = VerificationStatus.Confirmed,
                    CheckedByUserId = administrator.Id, CheckedAtUtc = DateTimeOffset.UtcNow, ReasonRaw = "現地照合"
                };
                db.AddRange(
                    district, category, import, household, person, related, deceased, site, root, area, space, original, internalMap, visitorMap, templateAsset,
                    new PersonSearchAlias { Id = AliasId, PersonId = PersonId, Kind = AliasKind.SearchAlias, TextRaw = "旧字", SearchKey = "旧字" },
                    new PersonHouseholdLink { Id = LinkId, PersonId = PersonId, HouseholdId = HouseholdId, RelationshipRaw = "世帯員" },
                    new KinshipLink { Id = Guid.NewGuid(), Kind = KinshipKind.ParentChild, LineageKind = LineageKind.Adopted,
                        FirstPersonId = PersonId, SecondPersonId = RelatedPersonId, RelationLabelRaw = "養女", SortOrder = 3, NoteRaw = "寺務用の続柄備考" },
                    new DeceasedHouseholdLink { Id = DeceasedHouseholdLinkId, DeceasedRecordId = DeceasedId, HouseholdId = HouseholdId, RelationshipRaw = "本家" },
                    new DeceasedPersonLink { Id = DeceasedPersonLinkId, DeceasedRecordId = DeceasedId, RelatedPersonId = RelatedPersonId, RoleLabelRaw = "関係者" },
                    new DharmaNameRecord { Id = PriorNameId, PersonId = PersonId, NameRaw = "元の寿号", SearchKey = "元の寿号",
                        Status = CurrentRecordStatus.Historical, Kind = DharmaNameKind.Jugo,
                        GrantedOn = ConfirmedDate(administrator.Id, "授与日の原文"), NoteRaw = "授与の備考" },
                    new DharmaNameRecord { Id = DharmaNameId, PersonId = PersonId, NameRaw = "法名", SearchKey = "法名",
                        Status = CurrentRecordStatus.Current, Kind = DharmaNameKind.Posthumous, CorrectionOfId = PriorNameId, ChangeReasonRaw = "改訂の原文" },
                    tabletSlot, new MemorialTabletRecord { Id = Guid.NewGuid(), HouseholdId = HouseholdId, DeceasedRecordId = DeceasedId,
                        BurialSpaceId = tabletSlot.Id, InscriptionRaw = "先祖代々之霊位", NoteRaw = "位牌の備考" },
                    new MemorialRuleSet { Id = RuleSetId, RuleSetCode = "historical", Version = 1, NameRaw = "年忌規則", EffectiveFromTargetYear = 2020, Status = RuleSetStatus.Retired, LeapDayPolicy = LeapDayPolicy.February28, ConfirmedByUserId = administrator.Id, ConfirmedAtUtc = DateTimeOffset.UtcNow },
                    new MemorialRuleItem { Id = RuleItemId, RuleSetId = RuleSetId, ItemCode = "one", Label = "一周忌", YearOffset = 1 },
                    new BurialRight { Id = PredecessorId, BurialSpaceId = SpaceId, HolderPersonId = RelatedPersonId, Status = CurrentRecordStatus.Historical, EndedOn = succession with { } },
                    new BurialRight { Id = BurialRightId, BurialSpaceId = SpaceId, HouseholdId = HouseholdId, HolderPersonId = PersonId, ContactPersonId = RelatedPersonId, EntryKind = EntryKind.Succession, PredecessorId = PredecessorId, Status = CurrentRecordStatus.Current, KnownSince = succession },
                    new IntermentRecord { Id = IntermentId, DeceasedRecordId = DeceasedId, BurialSpaceId = SpaceId, EntryKind = EntryKind.Baseline, Status = CurrentRecordStatus.Current, IntermentDate = ConfirmedDate(administrator.Id, "納骨原文") },
                    new GuideTemplateResource { TemplateSettingsId = template.Id, AssetId = TemplateAsset.AssetId },
                    new OperationReceipt { OperationId = ReceiptOperationId, ActorUserId = administrator.Id, OperationKind = "RestoreFixture.Seed", RequestDigest = new('A', 64), ResultReferenceJson = "{\"raw\":\"結果\"}", CommittedAtUtc = DateTimeOffset.UtcNow },
                    new AuditEvent { Id = AuditId, ActorKind = ActorKind.User, ActorUserId = administrator.Id, OccurredAtUtc = DateTimeOffset.UtcNow, OperationId = ReceiptOperationId, EntityType = nameof(Household), EntityId = HouseholdId, Action = "SeedScenario", BeforeAfterJson = "{\"formatVersion\":1,\"businessNoteRaw\":\"CredentialHash は業務原文\"}" },
                    new MaintenanceRun { Id = MaintenanceId, Kind = MaintenanceKind.Backup, TriggerKind = MaintenanceTrigger.Manual, SnapshotSequence = metadata.ContentChangeSequence, StartedAtUtc = DateTimeOffset.UtcNow, Status = MaintenanceStatus.Running, OutputReference = "seed-output" });
                metadata.ContentChangeSequence++;
                await db.SaveChangesAsync(token);
                db.AddRange(document, superseded,
                    new MapShape { MapRevisionId = SupersededRevisionId, ShapeId = supersededShape, ShapeKind = ShapeKind.Rectangle, X = 20, Y = 20, Width = 20, Height = 20, BurialSpaceId = SpaceId });
                await db.SaveChangesAsync(token);
                superseded.Status = MapRevisionStatus.Published;
                superseded.PublishedByUserId = administrator.Id; superseded.PublishedAtUtc = DateTimeOffset.UtcNow; superseded.PublicationNoteRaw = "初回公開原文";
                document.PublishedRevisionId = SupersededRevisionId;
                await db.SaveChangesAsync(token);
                db.AddRange(published, approval, verification,
                    new MapShape { MapRevisionId = PublishedRevisionId, ShapeId = PublishedShapeId, ShapeKind = ShapeKind.Rectangle, X = 10, Y = 10, Width = 20, Height = 20, BurialSpaceId = SpaceId, VerificationRecordId = VerificationId });
                await db.SaveChangesAsync(token);
                superseded.Status = MapRevisionStatus.Superseded;
                await db.SaveChangesAsync(token); // Release the partial unique Published slot before publishing the next version.
                published.Status = MapRevisionStatus.Published;
                published.PublishedByUserId = administrator.Id; published.PublishedAtUtc = DateTimeOffset.UtcNow; published.PublicationNoteRaw = "公開原文";
                published.VisitorBackgroundApprovalId = ApprovalId;
                document.PublishedRevisionId = PublishedRevisionId;
                await db.SaveChangesAsync(token);
                draft.VisitorBackgroundApprovalId = ApprovalId;
                draft.SchemaVersion = MapRevision.CurrentSchemaVersion;
                db.AddRange(draft,
                    new MapFacility { MapRevisionId = DraftRevisionId, MarkerId = marker.Id, Kind = marker.Kind, LabelRaw = "石段", X = marker.Position.X, Y = marker.Position.Y },
                    new MapShape { MapRevisionId = DraftRevisionId, ShapeId = Guid.NewGuid(), ShapeKind = ShapeKind.Rectangle, Width = 100, Height = 100,
                        Role = MapShapeRole.Structure, LocationNodeId = area.Id, StylePreset = MapShapeStyle.AreaZone, IsLocked = true, LabelRaw = "東区" },
                    new MapShape { MapRevisionId = DraftRevisionId, ShapeId = draftShape, ShapeKind = ShapeKind.Polygon, Polygon = polygon,
                        RotationDegrees = 30, X = 20, Y = 20, Width = 20, Height = 20, BurialSpaceId = SpaceId });
                await db.SaveChangesAsync(token);
                return true;
            }, default);
        }

        private static HistoricalDate ConfirmedDate(Guid administratorId, string raw) => new()
        {
            RawText = raw, SourceCalendar = CalendarKind.Gregorian, GregorianYear = 2020, Month = 1, Day = 2,
            Precision = DatePrecision.FullDate, GregorianBasis = GregorianBasis.ExplicitGregorian, VerificationStatus = VerificationStatus.Confirmed,
            VerifiedByUserId = administratorId, VerifiedAtUtc = DateTimeOffset.UtcNow
        };

        private static AssetDescriptor Descriptor(StoredAsset asset, AssetKind kind, Guid? derivative, string name) => new()
        {
            Id = asset.AssetId, StorageObjectId = asset.AssetId.ToString("N") + ".dasset", Kind = kind, DerivativeOfAssetId = derivative,
            MediaType = "application/octet-stream", OriginalFileNameRaw = name, KeyId = asset.KeyId, CryptoProfileId = asset.CryptoProfileId,
            PlaintextLength = asset.PlaintextLength, StoredLength = asset.StoredLength, PlaintextSha256 = asset.PlaintextSha256,
            CiphertextSha256 = asset.CiphertextSha256, MetadataPolicy = MetadataPolicy.PreservedInternal
        };

        private MapDraftInput Content(Guid shapeId, Guid? verificationId) => new(100, 100,
            [new MapShapeDraft(shapeId, new MapRectangle(shapeId == PublishedShapeId ? 10 : 20, shapeId == PublishedShapeId ? 10 : 20, 20, 20), SpaceId, verificationId, 0)],
            new MapBackgroundInput(InternalAsset.AssetId, 1, 0, 0), new MapBackgroundInput(VisitorAsset.AssetId, 1, 0, 0));

        private static MapRevision Revision(Guid id, Guid documentId, int version, MapRevisionStatus status, Guid? baseRevisionId, MapDraftInput content,
            AssetDescriptor internalAsset, AssetDescriptor visitorAsset) => new()
        {
            Id = id, MapDocumentId = documentId, Version = version, BaseRevisionId = baseRevisionId, Status = status, SchemaVersion = "1", CanvasWidth = content.CanvasWidth, CanvasHeight = content.CanvasHeight,
            CoordinateUnit = CoordinateUnit.LocalUnit, InternalBackgroundAssetId = internalAsset.Id, InternalBackgroundScale = content.InternalBackground!.Scale,
            InternalBackgroundOffsetX = content.InternalBackground.OffsetX, InternalBackgroundOffsetY = content.InternalBackground.OffsetY,
            VisitorBackgroundAssetId = visitorAsset.Id, VisitorBackgroundScale = content.VisitorBackground!.Scale,
            VisitorBackgroundOffsetX = content.VisitorBackground.OffsetX, VisitorBackgroundOffsetY = content.VisitorBackground.OffsetY,
            ContentDigest = MapContentDigest.Revision(content, internalAsset, visitorAsset)
        };

        internal sealed record FixtureAsset(StoredAsset Asset, byte[] Plaintext);

        public async ValueTask DisposeAsync()
        {
            Session.Dispose();
            await Manager.DisposeAsync();
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}

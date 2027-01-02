using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Burial;

public sealed partial class BurialService
{
    public ValueTask<LedgerSaveResult> SaveSiteAsync(SaveBurialSite request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        ValidationGuard.EnsureValid(BurialSiteInputValidator.ValidateFirst(request.Input));
        if (request.CreateMap && request.ExpectedRevision != 0) throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "BurialSite.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindSiteAsync(input.SiteId, token).ConfigureAwait(false);
            CheckRevision(input.SiteId, input.ExpectedRevision, row);
            var before = row is null ? null : BurialMappingProfileMaps.MapToBurialSiteInput(row);
            if (row is null)
            {
                row = new BurialSite { Id = input.SiteId }; repository.Add(row);
                var root = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = row.Id, Kind = LocationKind.Root, NameRaw = "全体" };
                repository.Add(root); operation.Audit(nameof(LocationNode), root.Id, "Create", root);
                if (input.CreateMap)
                {
                    var map = new MapDocument { Id = Guid.NewGuid(), BurialSiteId = row.Id, InternalNameRaw = input.Input.NameRaw, Status = MapDocumentStatus.Active };
                    var revision = new MapRevision
                    {
                        Id = Guid.NewGuid(), MapDocumentId = map.Id, SchemaVersion = MapRevision.CurrentSchemaVersion,
                        Version = 1, Status = MapRevisionStatus.Draft, CoordinateUnit = CoordinateUnit.LocalUnit,
                        CanvasWidth = 1000, CanvasHeight = 700, ContentDigest = MapContentDigest.Revision(new(1000, 700, []), null, null)
                    };
                    operation.Transaction.Maps.Add(map);
                    operation.Transaction.Maps.Add(revision);
                    operation.Audit(nameof(MapDocument), map.Id, "Create", map);
                    operation.Audit(nameof(MapRevision), revision.Id, "CreateDraft", revision);
                }
            }
            else repository.Update(row);
            row.NameRaw = input.Input.NameRaw; row.Kind = input.Input.Kind; row.NoteRaw = input.Input.NoteRaw;
            operation.Audit(nameof(BurialSite), row.Id, before is null ? "Create" : "Update", new { before, after = input.Input });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SaveLocationAsync(SaveLocation request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        ValidationGuard.EnsureValid(LocationInputValidator.ValidateFirst(request.Input));
        return executor.ExecuteAsync(request.OperationId, "Location.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindLocationAsync(input.LocationId, token).ConfigureAwait(false);
            CheckRevision(input.LocationId, input.ExpectedRevision, row);
            var value = input.Input;
            if (value.ParentId == input.LocationId || (await repository.FindLocationAsync(value.ParentId, token).ConfigureAwait(false)) is not { } parent || parent.BurialSiteId != value.BurialSiteId) throw Invalid();
            if (row is not null && (row.Kind == LocationKind.Root || row.BurialSiteId != value.BurialSiteId || row.ParentId != value.ParentId || row.Kind != value.Kind))
                throw new UseCaseException("LOCATION_MOVE_UNSUPPORTED", "階層の移動や種類の変更はできません。名称・番号・表示順を訂正してください。");
            var before = row is null ? null : BurialMappingProfileMaps.MapToLocationInput(row);
            if (row is null) { row = new LocationNode { Id = input.LocationId, BurialSiteId = value.BurialSiteId, ParentId = value.ParentId, Kind = value.Kind }; repository.Add(row); }
            else repository.Update(row);
            row.NameRaw = value.NameRaw; row.CodeRaw = value.CodeRaw; row.SortOrder = value.SortOrder;
            operation.Audit(nameof(LocationNode), row.Id, before is null ? "Create" : "Update", new { before, after = value });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SaveSpaceAsync(SaveBurialSpace request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        ValidationGuard.EnsureValid(BurialSpaceInputValidator.ValidateFirst(request.Input));
        return executor.ExecuteAsync(request.OperationId, "BurialSpace.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindSpaceAsync(input.SpaceId, token).ConfigureAwait(false);
            CheckRevision(input.SpaceId, input.ExpectedRevision, row);
            if (row?.IsDeleted == true) throw new UseCaseException("RECORD_DELETED", "この区画は削除されています。復元してから編集してください。");
            var data = input.Input;
            if ((await repository.FindLocationAsync(data.NumberingScopeNodeId, token).ConfigureAwait(false)) is not { } location || location.BurialSiteId != data.BurialSiteId) throw Invalid();
            if (row is not null && row.BurialSiteId != data.BurialSiteId)
                throw new UseCaseException("SPACE_MOVE_UNSUPPORTED", "別の施設には移動できません。");
            if (row is not null && row.NumberingScopeNodeId != data.NumberingScopeNodeId &&
                await repository.HasSpaceCodesAsync(data.NumberingScopeNodeId, [SearchText.Identity(data.CodeRaw)], token).ConfigureAwait(false))
                throw new UseCaseException("SPACE_CODE_EXISTS", "移動先に同じ番号があります。ごみ箱も確認してください。");
            if (row is not null && (data.UsageStatus is UsageStatus.Vacant or UsageStatus.UnderMaintenance ||
                (row.Kind == BurialSpaceKind.MemorialTabletSlot) != (data.Kind == BurialSpaceKind.MemorialTabletSlot)) &&
                await repository.HasOccupantsAsync(input.SpaceId, token).ConfigureAwait(false))
                throw new UseCaseException("SPACE_OCCUPIED", "使用者・納骨・位牌の登録があるため、使用状況または種別を変更できません。");
            var before = row is null ? null : BurialMappingProfileMaps.MapToBurialSpaceInput(row);
            if (row is null) { row = new BurialSpace { Id = input.SpaceId }; repository.Add(row); } else repository.Update(row);
            ApplySpace(operation, row, data, before);
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> RegisterSpacesAsync(RegisterBurialSpaces request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidationGuard.EnsureValid(RegisterBurialSpacesValidator.ValidateFirst(request));
        var codes = request.Series.Codes();
        return executor.ExecuteAsync(request.OperationId, "BurialSpace.RegisterSeries.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var location = await repository.FindLocationAsync(input.ScopeId, token).ConfigureAwait(false);
            if (location?.BurialSiteId != input.SiteId) throw Invalid();
            if (await repository.HasSpaceCodesAsync(input.ScopeId, codes.Select(SearchText.Identity).ToArray(), token).ConfigureAwait(false))
                throw new UseCaseException("SPACE_CODE_EXISTS", "同じ階層に登録済みの番号が含まれています。ごみ箱と番号範囲を確認してください。");
            for (var i = 0; i < codes.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var row = new BurialSpace { Id = i == 0 ? input.FirstSpaceId : Guid.NewGuid() };
                repository.Add(row);
                var data = new BurialSpaceInput(input.SiteId, input.ScopeId, codes[i], input.Kind,
                    CheckStatus: input.LocationEvidence is null ? VerificationStatus.Unverified : VerificationStatus.Confirmed,
                    CheckReasonRaw: input.LocationEvidence, RestrictionStatus: input.Restriction);
                ApplySpace(operation, row, data, null);
            }
            return new LedgerSaveResult(input.FirstSpaceId, 1, operation.ResultContentSequence);
        }, cancellationToken);
    }

    internal static void ApplySpace(WorkspaceOperation operation, BurialSpace row, BurialSpaceInput data, BurialSpaceInput? before)
    {
        row.BurialSiteId = data.BurialSiteId; row.NumberingScopeNodeId = data.NumberingScopeNodeId;
        row.CodeRaw = data.CodeRaw; row.CodeKey = SearchText.Identity(data.CodeRaw); row.Kind = data.Kind; row.UsageStatus = data.UsageStatus;
        if (before?.CheckStatus != data.CheckStatus || before?.CheckReasonRaw != data.CheckReasonRaw || before?.CodeRaw != data.CodeRaw)
        {
            row.CheckedByUserId = data.CheckStatus == VerificationStatus.Confirmed ? operation.ActorId : null;
            row.CheckedAtUtc = data.CheckStatus == VerificationStatus.Confirmed ? operation.Time : null;
        }
        row.CheckStatus = data.CheckStatus; row.CheckReasonRaw = data.CheckReasonRaw;
        row.RestrictionStatus = data.RestrictionStatus; row.RestrictionNoteRaw = data.RestrictionNoteRaw; row.NoteRaw = data.NoteRaw;
        operation.Audit(nameof(BurialSpace), row.Id, before is null ? "Create" : "Update", new { before, after = data, row.CheckedByUserId, row.CheckedAtUtc });
    }

    public ValueTask<LedgerSaveResult> SetDeletedAsync(SetBurialSpaceDeleted request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return executor.ExecuteAsync(request.OperationId, "BurialSpace.SetDeleted.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindSpaceAsync(input.SpaceId, token).ConfigureAwait(false);
            if (row is null || input.ExpectedRevision < 1 || row.Revision != input.ExpectedRevision) throw Conflict();
            if (row.IsDeleted == input.Deleted) throw new UseCaseException("STATE_UNCHANGED", "すでに指定した状態です。");
            if (input.Deleted && (await repository.HasOccupantsAsync(row.Id, token).ConfigureAwait(false) || await repository.HasMapLinksAsync(row.Id, token).ConfigureAwait(false)))
                throw new UseCaseException("HAS_DEPENDENCIES", "使用者・納骨・位牌・図面との関連があるため、この区画を削除できません。");
            row.IsDeleted = input.Deleted; row.DeletedAtUtc = input.Deleted ? operation.Time : null;
            row.DeletedByUserId = input.Deleted ? operation.ActorId : null; row.DeleteReason = null;
            operation.Audit(nameof(BurialSpace), row.Id, input.Deleted ? "Delete" : "Restore", new { before = !input.Deleted, after = input.Deleted });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }
}

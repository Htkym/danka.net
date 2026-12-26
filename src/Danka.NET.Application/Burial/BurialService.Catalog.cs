using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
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
        InputValidation.Text(request.Input.NameRaw, "施設名", 512, true); InputValidation.Text(request.Input.NoteRaw, "施設の備考", 16384);
        InputValidation.Text(request.Reason, "変更理由", 2048, request.ExpectedRevision != 0);
        if (!Enum.IsDefined(request.Input.Kind)) throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "BurialSite.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindSiteAsync(input.SiteId, token).ConfigureAwait(false);
            CheckRevision(input.SiteId, input.ExpectedRevision, row);
            var before = row is null ? null : new BurialSiteInput(row.NameRaw, row.Kind, row.NoteRaw);
            if (row is null)
            {
                row = new BurialSite { Id = input.SiteId }; repository.Add(row);
                var root = new LocationNode { Id = Guid.NewGuid(), BurialSiteId = row.Id, Kind = LocationKind.Root, NameRaw = "全体" };
                repository.Add(root); operation.Audit(nameof(LocationNode), root.Id, "Create", null, root);
            }
            else repository.Update(row);
            row.NameRaw = input.Input.NameRaw; row.Kind = input.Input.Kind; row.NoteRaw = input.Input.NoteRaw;
            operation.Audit(nameof(BurialSite), row.Id, before is null ? "Create" : "Update", input.Reason, new { before, after = input.Input });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SaveLocationAsync(SaveLocation request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        InputValidation.Text(request.Input.NameRaw, "階層名", 512, true); InputValidation.Text(request.Input.CodeRaw, "階層番号", 128);
        InputValidation.Text(request.Reason, "変更理由", 2048, request.ExpectedRevision != 0);
        if (!Enum.IsDefined(request.Input.Kind) || request.Input.Kind == LocationKind.Root) throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "Location.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindLocationAsync(input.LocationId, token).ConfigureAwait(false);
            CheckRevision(input.LocationId, input.ExpectedRevision, row);
            var value = input.Input;
            if (value.ParentId == input.LocationId || (await repository.FindLocationAsync(value.ParentId, token).ConfigureAwait(false)) is not { } parent || parent.BurialSiteId != value.BurialSiteId) throw Invalid();
            if (row is not null && (row.Kind == LocationKind.Root || row.BurialSiteId != value.BurialSiteId || row.ParentId != value.ParentId || row.Kind != value.Kind))
                throw new UseCaseException("LOCATION_MOVE_UNSUPPORTED", "階層の移動や種類の変更はできません。名称・番号・表示順を訂正してください。");
            var before = row is null ? null : new LocationInput(row.BurialSiteId, row.ParentId!.Value, row.Kind, row.NameRaw, row.CodeRaw, row.SortOrder);
            if (row is null) { row = new LocationNode { Id = input.LocationId, BurialSiteId = value.BurialSiteId, ParentId = value.ParentId, Kind = value.Kind }; repository.Add(row); }
            else repository.Update(row);
            row.NameRaw = value.NameRaw; row.CodeRaw = value.CodeRaw; row.SortOrder = value.SortOrder;
            operation.Audit(nameof(LocationNode), row.Id, before is null ? "Create" : "Update", input.Reason, new { before, after = value });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SaveSpaceAsync(SaveBurialSpace request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        var value = request.Input;
        InputValidation.Text(value.CodeRaw, "区画番号", 256, true); InputValidation.Text(value.NoteRaw, "区画の備考", 16384);
        InputValidation.Text(value.CheckReasonRaw, "確認根拠", 4096, value.CheckStatus == VerificationStatus.Confirmed);
        InputValidation.Text(value.RestrictionNoteRaw, "制限の備考", 4096); InputValidation.Text(request.Reason, "変更理由", 2048, request.ExpectedRevision != 0);
        if (!Enum.IsDefined(value.Kind) || !Enum.IsDefined(value.UsageStatus) || !Enum.IsDefined(value.CheckStatus) || !Enum.IsDefined(value.RestrictionStatus)) throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "BurialSpace.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindSpaceAsync(input.SpaceId, token).ConfigureAwait(false);
            CheckRevision(input.SpaceId, input.ExpectedRevision, row);
            if (row?.IsDeleted == true) throw new UseCaseException("RECORD_DELETED", "この区画は削除されています。復元してから編集してください。");
            var data = input.Input;
            if ((await repository.FindLocationAsync(data.NumberingScopeNodeId, token).ConfigureAwait(false)) is not { } location || location.BurialSiteId != data.BurialSiteId) throw Invalid();
            if (row is not null && (row.BurialSiteId != data.BurialSiteId || row.NumberingScopeNodeId != data.NumberingScopeNodeId))
                throw new UseCaseException("SPACE_MOVE_UNSUPPORTED", "区画の施設・番号範囲は変更できません。");
            if (data.UsageStatus is UsageStatus.Vacant or UsageStatus.UnderMaintenance && await repository.HasOccupantsAsync(input.SpaceId, token).ConfigureAwait(false))
                throw new UseCaseException("SPACE_OCCUPIED", "現在使用者または納骨記録がある区画を空きや整備中にはできません。");
            var before = row is null ? null : ToInput(row);
            if (row is null) { row = new BurialSpace { Id = input.SpaceId }; repository.Add(row); } else repository.Update(row);
            ApplySpace(operation, row, data, before, input.Reason);
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> RegisterSpacesAsync(RegisterBurialSpaces request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.FirstSpaceId == Guid.Empty || request.SiteId == Guid.Empty || request.ScopeId == Guid.Empty ||
            request.Series is null || !Enum.IsDefined(request.Kind) || !Enum.IsDefined(request.Restriction)) throw Invalid();
        InputValidation.Text(request.LocationEvidence, "確認根拠", 4096, request.LocationEvidence is not null);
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
                ApplySpace(operation, row, data, null, null);
            }
            return new LedgerSaveResult(input.FirstSpaceId, 1, operation.ResultContentSequence);
        }, cancellationToken);
    }

    internal static void ApplySpace(WorkspaceOperation operation, BurialSpace row, BurialSpaceInput data, BurialSpaceInput? before, string? reason)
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
        operation.Audit(nameof(BurialSpace), row.Id, before is null ? "Create" : "Update", reason, new { before, after = data, row.CheckedByUserId, row.CheckedAtUtc });
    }

    public ValueTask<LedgerSaveResult> SetDeletedAsync(SetBurialSpaceDeleted request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); InputValidation.Text(request.Reason, "削除・復元理由", 2048, true);
        return executor.ExecuteAsync(request.OperationId, "BurialSpace.SetDeleted.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindSpaceAsync(input.SpaceId, token).ConfigureAwait(false);
            if (row is null || input.ExpectedRevision < 1 || row.Revision != input.ExpectedRevision) throw Conflict();
            if (row.IsDeleted == input.Deleted) throw new UseCaseException("STATE_UNCHANGED", "すでに指定した状態です。");
            if (input.Deleted && (await repository.HasOccupantsAsync(row.Id, token).ConfigureAwait(false) || await repository.HasMapLinksAsync(row.Id, token).ConfigureAwait(false)))
                throw new UseCaseException("HAS_DEPENDENCIES", "使用者・納骨・保持中の地図版との関連があるため、この区画を削除できません。");
            row.IsDeleted = input.Deleted; row.DeletedAtUtc = input.Deleted ? operation.Time : null;
            row.DeletedByUserId = input.Deleted ? operation.ActorId : null; row.DeleteReason = input.Deleted ? input.Reason : null;
            operation.Audit(nameof(BurialSpace), row.Id, input.Deleted ? "Delete" : "Restore", input.Reason, new { before = !input.Deleted, after = input.Deleted });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }
}

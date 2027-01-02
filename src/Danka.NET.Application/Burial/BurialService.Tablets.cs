using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Burial;

public sealed partial class BurialService
{
    public ValueTask<LedgerSaveResult> SaveTabletAsync(SaveMemorialTablet request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Input);
        ValidationGuard.EnsureValid(MemorialTabletInputValidator.ValidateFirst(request.Input));
        return executor.ExecuteAsync(request.OperationId, "MemorialTablet.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var data = input.Input;
            var row = await repository.FindTabletAsync(input.TabletId, token).ConfigureAwait(false);
            CheckRevision(input.TabletId, input.ExpectedRevision, row);
            if (row?.IsDeleted == true) throw Conflict();
            if (data.HouseholdId is { } household && await operation.Transaction.Households.FindAsync(household, token).ConfigureAwait(false) is not { IsDeleted: false }) throw Invalid();
            if (data.DeceasedRecordId is { } deceased && await operation.Transaction.People.FindDeceasedAsync(deceased, token).ConfigureAwait(false) is not { IsDeleted: false }) throw Invalid();
            var target = await SlotAsync(repository, data.BurialSpaceId, token).ConfigureAwait(false);
            var before = row is null ? null : BurialMappingProfileMaps.MapToMemorialTabletInput(row);
            if (before?.BurialSpaceId != target.Id)
            {
                if (await repository.HasOccupantsAsync(target.Id, token).ConfigureAwait(false))
                    throw new UseCaseException("SPACE_OCCUPIED", "この位置にはすでに位牌があります。入れ替えを選んでください。");
                if (before is not null)
                {
                    var source = await SlotAsync(repository, before.BurialSpaceId, token).ConfigureAwait(false);
                    ChangeUsage(operation, source, UsageStatus.Vacant);
                }
                ChangeUsage(operation, target, UsageStatus.InUse);
            }
            if (row is null)
            {
                row = new MemorialTabletRecord { Id = input.TabletId };
                repository.Add(row);
            }
            else repository.Update(row);
            row.BurialSpaceId = target.Id;
            row.HouseholdId = data.HouseholdId;
            row.DeceasedRecordId = data.DeceasedRecordId;
            row.InscriptionRaw = data.InscriptionRaw;
            row.NoteRaw = data.NoteRaw;
            operation.Audit(nameof(MemorialTabletRecord), row.Id, before is null ? "Create" : "Update", new { before, after = data });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SwapTabletsAsync(SwapMemorialTablets request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.FirstSpaceId == request.SecondSpaceId) throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "MemorialTablet.Swap.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var first = await SlotAsync(repository, input.FirstSpaceId, token).ConfigureAwait(false);
            var second = await SlotAsync(repository, input.SecondSpaceId, token).ConfigureAwait(false);
            if (first.Revision != input.FirstRevision || second.Revision != input.SecondRevision) throw Conflict();
            if (first.BurialSiteId != second.BurialSiteId) throw Invalid();
            var tablets = await repository.TabletsAsync([first.Id, second.Id], token).ConfigureAwait(false);
            if (tablets.Count == 0) throw new UseCaseException("TABLET_EMPTY", "どちらの位置にも位牌がありません。");
            foreach (var tablet in tablets)
            {
                var before = tablet.BurialSpaceId;
                tablet.BurialSpaceId = before == first.Id ? second.Id : first.Id;
                operation.Audit(nameof(MemorialTabletRecord), tablet.Id, "Swap",
                    new { before = new { BurialSpaceId = before }, after = new { tablet.BurialSpaceId } });
            }
            foreach (var slot in new[] { first, second })
            {
                var usage = tablets.Any(t => t.BurialSpaceId == slot.Id) ? UsageStatus.InUse : UsageStatus.Vacant;
                if (slot.UsageStatus == usage) repository.Update(slot);
                else ChangeUsage(operation, slot, usage);
            }
            return new LedgerSaveResult(first.Id, checked(input.FirstRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> RemoveTabletAsync(RemoveMemorialTablet request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return executor.ExecuteAsync(request.OperationId, "MemorialTablet.Remove.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var row = await repository.FindTabletAsync(input.TabletId, token).ConfigureAwait(false);
            if (row is not { IsDeleted: false } || row.Revision != input.ExpectedRevision) throw Conflict();
            var slot = await SlotAsync(repository, row.BurialSpaceId, token).ConfigureAwait(false);
            row.IsDeleted = true;
            row.DeletedByUserId = operation.ActorId;
            row.DeletedAtUtc = operation.Time;
            ChangeUsage(operation, slot, UsageStatus.Vacant);
            operation.Audit(nameof(MemorialTabletRecord), row.Id, "Delete", new { before = BurialMappingProfileMaps.MapToMemorialTabletInput(row) });
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    private static async ValueTask<BurialSpace> SlotAsync(IBurialRepository repository, Guid id, CancellationToken token)
    {
        var slot = await repository.FindSpaceAsync(id, token).ConfigureAwait(false);
        if (slot is not { IsDeleted: false, Kind: BurialSpaceKind.MemorialTabletSlot })
            throw new UseCaseException("TABLET_SLOT_REQUIRED", "位牌位置を選んでください。");
        if (slot.UsageStatus == UsageStatus.UnderMaintenance) throw UnderMaintenance();
        return slot;
    }
}

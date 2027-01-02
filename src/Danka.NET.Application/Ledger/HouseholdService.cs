using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Ledger;

public sealed class HouseholdService
{
    private readonly WorkspaceExecutor executor;

    public HouseholdService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? timeProvider = null) =>
        executor = new(transactions, session, timeProvider ?? TimeProvider.System);

    public ValueTask<HouseholdSaveResult> SaveAsync(SaveHousehold request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Input is null) throw new UseCaseException("VALIDATION_FAILED", "世帯の保存内容を確認してください。");
        ValidateInput(request.Input);
        return executor.ExecuteAsync(request.OperationId, "Household.Save.v1", Permission.EditLedger, request, SaveCoreAsync, cancellationToken);
    }

    public ValueTask<HouseholdSaveResult> RegisterAsync(RegisterHouseholdBundle request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Input is not { RepresentativePersonId: null } || request.Family is null)
            throw new UseCaseException("VALIDATION_FAILED", "新規世帯と代表者を確認してください。");
        ValidateInput(request.Input);
        request = request with { Family = request.Family.ToArray() };
        foreach (var member in request.Family.Prepend(request.Representative))
        {
            if (member?.Person is null) throw new UseCaseException("VALIDATION_FAILED", "家族の情報を確認してください。");
            PersonService.ValidateInput(member.Person);
            if (member.LivingName is { } name) DharmaNames.Validate(new(null, name));
            InputValidation.Text(member.RelationshipRaw, "続柄", 512);
        }
        return executor.ExecuteAsync(request.OperationId, "Household.RegisterBundle.v1", Permission.EditLedger, request,
            (operation, bundle, token) => SaveCoreAsync(operation, new(bundle.OperationId, bundle.HouseholdId, 0, bundle.Input, bundle.GeneratedCode), token, bundle),
            cancellationToken);
    }

    public ValueTask<HouseholdSaveResult> SetDeletedAsync(SetHouseholdDeleted request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return executor.ExecuteAsync(request.OperationId, "Household.SetDeleted.v1", Permission.DeleteOrRestore, request, SetDeletedCoreAsync, cancellationToken);
    }

    public ValueTask<IReadOnlyList<HouseholdListRow>> ListAsync(string? search = null, Guid? districtId = null, Guid? categoryId = null, bool deleted = false, int? take = null, CancellationToken cancellationToken = default)
    {
        var key = InputValidation.Search(search, take);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, (transaction, token) =>
            transaction.Households.ListHouseholdAsync(key, districtId, categoryId, deleted, take, token), cancellationToken);
    }

    public ValueTask<HouseholdDetails?> GetAsync(Guid id, CancellationToken cancellationToken = default, bool deleted = false) =>
        executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read,
            (transaction, token) => transaction.Households.GetDetailsAsync(id, deleted, token), cancellationToken);

    public ValueTask<IReadOnlyList<HouseholdDetails>> SearchAsync(string? search = null, Guid? districtId = null, Guid? categoryId = null,
        bool deleted = false, int skip = 0, int take = 100, CancellationToken cancellationToken = default)
    {
        var key = InputValidation.Search(search, take, skip);
        return executor.ReadAsync<IReadOnlyList<HouseholdDetails>>(deleted ? Permission.DeleteOrRestore : Permission.Read, (transaction, token) =>
            transaction.Households.SearchAsync(key, districtId, categoryId, deleted, skip, take, token), cancellationToken);
    }

    private static ValueTask<HouseholdSaveResult> SaveCoreAsync(WorkspaceOperation operation, SaveHousehold request, CancellationToken token) =>
        SaveCoreAsync(operation, request, token, null);

    private static async ValueTask<HouseholdSaveResult> SaveCoreAsync(WorkspaceOperation operation, SaveHousehold request,
        CancellationToken token, RegisterHouseholdBundle? bundle)
    {
        if (request.HouseholdId == Guid.Empty || request.ExpectedRevision < 0 || request.Input is null)
            throw new UseCaseException("VALIDATION_FAILED", "世帯の保存内容を確認してください。");
        var repository = operation.Transaction.Households;
        var existing = await repository.FindAsync(request.HouseholdId, token).ConfigureAwait(false);
        if (request.ExpectedRevision == 0 ? existing is not null : existing is null || existing.Revision != request.ExpectedRevision)
            throw Conflict();
        if (existing?.IsDeleted == true) throw new UseCaseException("RECORD_DELETED", "この世帯は削除されています。管理者による復元が必要です。");
        var before = existing is null ? null : HouseholdDetails.From(existing);
        await ValidateReferencesAsync(repository, request.Input, before?.Input, token).ConfigureAwait(false);
        if (request.Input.RepresentativePersonId is { } candidate && before?.Input.RepresentativePersonId != candidate &&
            await operation.Transaction.People.HasDeceasedAsync(candidate, Guid.Empty, token).ConfigureAwait(false))
            throw new UseCaseException("SUCCESSOR_INVALID", "代表者には存命の人物を指定してください。");
        var entity = existing ?? new Household { Id = request.HouseholdId };
        var input = request.Input;
        if (bundle is not null)
        {
            foreach (var member in bundle.Family.Prepend(bundle.Representative))
            {
                var person = PersonService.Store(operation, Guid.NewGuid(), member.Person);
                if (member.LivingName is { } name)
                    await DharmaNames.SaveLivingAsync(operation, person.Id, new(null, name), token).ConfigureAwait(false);
                var link = new PersonHouseholdLink
                {
                    Id = Guid.NewGuid(), HouseholdId = entity.Id, PersonId = person.Id, RelationshipRaw = member.RelationshipRaw
                };
                repository.AddPersonLink(link);
                operation.Audit(nameof(PersonHouseholdLink), link.Id, "Create", new { link.PersonId, link.HouseholdId, link.RelationshipRaw });
                input = input.RepresentativePersonId is null ? input with { RepresentativePersonId = person.Id } : input;
            }
        }
        var code = string.IsNullOrWhiteSpace(input.HouseholdCode) ? null : input.HouseholdCode;
        if (code is not null && await repository.CodeInUseAsync(SearchText.Identity(code), entity.Id, token).ConfigureAwait(false))
        {
            if (existing is not null || !request.GeneratedCode)
                throw new UseCaseException("HOUSEHOLD_CODE_DUPLICATE", "この世帯番号は登録済みです。削除済みの世帯も含めて確認してください。");
            code = null;
        }
        if (existing is null && code is null)
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                code = HouseholdCodeGenerator.Generate();
                if (!await repository.CodeInUseAsync(SearchText.Identity(code), entity.Id, token).ConfigureAwait(false)) break;
                code = null;
            }
            if (code is null) throw NumberUnavailable();
        }
        input = input with { HouseholdCode = code };
        Assign(entity, input);
        if (existing is null) repository.Add(entity);
        else repository.Update(entity);
        if (bundle is null && input.RepresentativePersonId is { } personId)
            await EnsureRepresentativeLinkAsync(operation, entity.Id, personId, token).ConfigureAwait(false);
        operation.Audit(nameof(Household), entity.Id, existing is null ? "Create" : "Update",
            new { before = before?.Input, after = input });
        return new(entity.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    internal static async ValueTask EnsureRepresentativeLinkAsync(WorkspaceOperation operation, Guid householdId, Guid personId, CancellationToken token)
    {
        var repository = operation.Transaction.Households;
        if (await repository.HasPersonLinkAsync(householdId, personId, token).ConfigureAwait(false)) return;
        var link = new PersonHouseholdLink { Id = Guid.NewGuid(), HouseholdId = householdId, PersonId = personId };
        repository.AddPersonLink(link);
        operation.Audit(nameof(PersonHouseholdLink), link.Id, "Create", new { link.PersonId, link.HouseholdId });
    }

    private static async ValueTask<HouseholdSaveResult> SetDeletedCoreAsync(WorkspaceOperation operation, SetHouseholdDeleted request, CancellationToken token)
    {
        var repository = operation.Transaction.Households;
        var entity = await repository.FindAsync(request.HouseholdId, token).ConfigureAwait(false);
        if (entity is null || entity.Revision != request.ExpectedRevision || request.ExpectedRevision < 1) throw Conflict();
        if (entity.IsDeleted == request.Deleted) throw new UseCaseException("STATE_UNCHANGED", "すでに指定した状態です。最新の一覧を確認してください。");
        if (request.Deleted && await repository.HasDependenciesAsync(entity.Id, token).ConfigureAwait(false))
            throw new UseCaseException("HAS_DEPENDENCIES", "有効な家族・故人・墓所・位牌との関連があるため削除できません。関連する記録を確認してください。");
        if (!request.Deleted) await ValidateReferencesAsync(repository, HouseholdDetails.From(entity).Input, null, token).ConfigureAwait(false);
        entity.IsDeleted = request.Deleted;
        entity.DeletedAtUtc = request.Deleted ? operation.Time : null;
        entity.DeletedByUserId = request.Deleted ? operation.ActorId : null;
        entity.DeleteReason = null;
        operation.Audit(nameof(Household), entity.Id, request.Deleted ? "Delete" : "Restore",
            new { before = !request.Deleted, after = request.Deleted });
        return new(entity.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    internal static void Assign(Household entity, HouseholdInput input)
    {
        entity.HouseholdCode = input.HouseholdCode;
        entity.DisplayNameRaw = input.DisplayNameRaw;
        entity.MaintenanceFeeYen = input.MaintenanceFeeYen;
        entity.GraveStatus = input.GraveStatus;
        entity.BuddhaCountOverride = input.BuddhaCountOverride;
        entity.PostalCodeRaw = input.PostalCodeRaw; entity.AddressRaw = input.AddressRaw; entity.PhoneRaw = input.PhoneRaw;
        entity.DistrictId = input.DistrictId; entity.CategoryId = input.CategoryId;
        entity.RepresentativePersonId = input.RepresentativePersonId; entity.NoteRaw = input.NoteRaw;
        entity.SearchKey = SearchText.Normalize(input.DisplayNameRaw);
        if (input.HouseholdCode is not null) entity.SearchKey += "\n" + SearchText.Normalize(input.HouseholdCode);
    }

    public static void ValidateInput(HouseholdInput input) =>
        ValidationGuard.EnsureValid(HouseholdInputValidator.ValidateFirst(input));

    private static async ValueTask ValidateReferencesAsync(IHouseholdRepository repository, HouseholdInput input, HouseholdInput? before, CancellationToken token)
    {
        if (input.DistrictId is { } district && (before?.DistrictId != district) && !await repository.IsActiveLookupAsync(district, LookupKind.District, token).ConfigureAwait(false) ||
            input.CategoryId is { } category && (before?.CategoryId != category) && !await repository.IsActiveLookupAsync(category, LookupKind.HouseholdCategory, token).ConfigureAwait(false) ||
            input.RepresentativePersonId is { } person && !await repository.IsActivePersonAsync(person, token).ConfigureAwait(false))
            throw new UseCaseException("REFERENCE_INVALID", "地区・区分・代表者に有効な記録を指定してください。");
    }

    internal static UseCaseException NumberUnavailable() => new("HOUSEHOLD_CODE_UNAVAILABLE", "世帯番号を作成できませんでした。もう一度お試しください。");

    private static UseCaseException Conflict() => new("CONFLICT", "保存先の内容が変更されています。入力を保持したまま最新の内容を確認してください。");
}

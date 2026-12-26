using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public sealed partial class AdminSecurityService(IWorkspaceTransactionFactory transactions, AuthenticationSession session,
    IPasswordCredentials passwords, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public ValueTask<IReadOnlyList<AppUserDetails>> GetUsersAsync(CancellationToken cancellationToken = default) =>
        new WorkspaceExecutor(transactions, session, clock).ReadAsync(Permission.ManageUsers,
            (transaction, token) => transaction.Admin.ListUsersAsync(token), cancellationToken);

    public ValueTask<AuditOptions> GetAuditOptionsAsync(CancellationToken cancellationToken = default) =>
        new WorkspaceExecutor(transactions, session, clock).ReadAsync(Permission.ReadAudit,
            (transaction, token) => transaction.Admin.AuditOptionsAsync(token), cancellationToken);

    public ValueTask<IReadOnlyList<AuditEventDetails>> GetAuditEventsAsync(GetAuditEvents request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Limit is < 1 or > 100 || request.BeforeSequence is <= 0)
            throw new UseCaseException("VALIDATION_FAILED", "監査履歴の読込範囲を確認してください。");
        if (request.Conditions is { } filter)
        {
            if (filter.From > filter.To) throw new UseCaseException("DATE_INVALID", "開始日は終了日以前の日付を指定してください。");
            InputValidation.Text(filter.Time, "日時", 64);
            InputValidation.Text(filter.Entity, "対象の種類", 256);
            InputValidation.Text(filter.Action, "操作", 256);
        }
        return new WorkspaceExecutor(transactions, session, clock).ReadAsync(Permission.ReadAudit,
            (transaction, token) => transaction.Admin.ListAuditEventsAsync(request, token), cancellationToken);
    }

    public async ValueTask<AppUserDetails> SaveUserAsync(SaveAppUser request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OperationId == Guid.Empty || request.Id == Guid.Empty || request.ExpectedRevision < 0 ||
            !Enum.IsDefined(request.Role) || !Enum.IsDefined(request.Status))
            throw new UseCaseException("VALIDATION_FAILED", "利用者の入力を確認してください。");
        InputValidation.Text(request.LoginName, "利用者名", 128, required: true);
        InputValidation.Text(request.DisplayName, "表示名", 512, required: true);
        InputValidation.Text(request.Reason, "変更理由", 2048, required: true);
        var normalized = LoginNames.Normalize(request.LoginName);
        var hasPassword = request.Password is not null;
        if (request.ExpectedRevision == 0 && !hasPassword)
            throw new UseCaseException("PASSWORD_POLICY", "新しい利用者にはパスワードを指定してください。");

        // Only non-secret metadata enters the receipt digest. Replay verifies the supplied password
        // against the current hash after checking the committed target revision and security version.
        var metadata = JsonSerializer.SerializeToUtf8Bytes(new
        {
            request.Id, request.ExpectedRevision, request.LoginName, request.DisplayName,
            request.Role, request.Status, request.Reason, hasPassword
        });
        string digest;
        try { digest = Convert.ToHexString(SHA256.HashData(metadata)); }
        finally { CryptographicOperations.ZeroMemory(metadata); }

        var lease = session.Capture(Permission.ManageUsers);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        await using var transaction = await transactions.BeginAsync(token).ConfigureAwait(false);
        var actor = await transaction.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
        session.Commit(lease, Permission.ManageUsers, actor, static () => true);
        var repository = transaction.Admin;
        var receipt = await transaction.FindReceiptAsync(request.OperationId, token).ConfigureAwait(false);
        if (receipt is not null)
        {
            if (receipt.ActorUserId != lease.User.UserId || receipt.OperationKind != "Security.AppUser.v1" || receipt.RequestDigest != digest)
                throw new UseCaseException("OPERATION_MISMATCH", "同じ保存要求の識別子に異なる内容が指定されています。入力を確認してください。");
            AppUserDetails result;
            try { result = JsonSerializer.Deserialize<AppUserDetails>(receipt.ResultReferenceJson) ?? throw InvalidReceipt(); }
            catch (JsonException) { throw InvalidReceipt(); }
            var current = await repository.FindUserAsync(request.Id, token).ConfigureAwait(false);
            if (result.Id != request.Id || current is null || current.Revision != result.Revision || current.SecurityVersion != result.SecurityVersion)
                throw new UseCaseException("USER_STATE_CHANGED", "利用者が後から変更されています。最新の内容を読み込んでください。");
            if (hasPassword && !passwords.Matches(current, request.Password!))
                throw new UseCaseException("OPERATION_MISMATCH", "同じ保存要求の識別子に異なる内容が指定されています。入力を確認してください。");
            token.ThrowIfCancellationRequested();
            return session.Commit(lease, Permission.ManageUsers, actor, () => result);
        }

        var existing = await repository.FindUserAsync(request.Id, token).ConfigureAwait(false);
        if (request.ExpectedRevision == 0 ? existing is not null : existing is null || existing.Revision != request.ExpectedRevision)
            throw new UseCaseException("CONFLICT", "利用者が変更されています。入力を保持して最新の内容を確認してください。");
        if (await repository.LoginUsedAsync(normalized, request.Id, token).ConfigureAwait(false))
            throw new UseCaseException("LOGIN_CONFLICT", "同じ利用者名が登録されています。");
        if (existing is { Role: UserRole.Administrator, Status: UserStatus.Active } &&
            (request.Role != UserRole.Administrator || request.Status != UserStatus.Active) &&
            !await repository.HasOtherActiveAdministratorAsync(request.Id, token).ConfigureAwait(false))
            throw new UseCaseException("LAST_ADMINISTRATOR", "最後の有効な管理者を停止・降格できません。先に別の管理者を登録してください。");

        var now = clock.GetUtcNow();
        var before = existing is null ? null : Details(existing);
        var user = existing ?? new AppUser { Id = request.Id, CredentialUpdatedAtUtc = now };
        var securityChanged = existing is null || user.LoginName != request.LoginName || user.NormalizedLoginName != normalized || user.Role != request.Role ||
            user.Status != request.Status || hasPassword;
        user.LoginName = request.LoginName;
        user.NormalizedLoginName = normalized;
        user.DisplayNameRaw = request.DisplayName;
        user.Role = request.Role;
        user.Status = request.Status;
        if (hasPassword)
        {
            user.CredentialHash = passwords.Hash(user, request.Password!);
            user.CredentialProfileVersion = 1;
            user.CredentialUpdatedAtUtc = now;
            user.FailedAttemptCount = 0;
            user.LockoutUntilUtc = null;
        }
        if (existing is null) repository.Add(user);
        else
        {
            if (securityChanged) user.SecurityVersion = checked(user.SecurityVersion + 1);
            repository.Update(user);
        }
        var resultDetails = Details(user) with { Revision = checked(request.ExpectedRevision + 1) };
        var audit = new AuditEvent
        {
            Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = lease.User.UserId,
            OperationId = request.OperationId, OccurredAtUtc = now, EntityType = nameof(AppUser), EntityId = user.Id,
            Action = existing is null ? "Create" : "Update", Reason = request.Reason,
            BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, before, after = resultDetails, passwordChanged = hasPassword })
        };
        receipt = new OperationReceipt
        {
            OperationId = request.OperationId, ActorUserId = lease.User.UserId, OperationKind = "Security.AppUser.v1",
            RequestDigest = digest, ResultReferenceJson = JsonSerializer.Serialize(resultDetails), CommittedAtUtc = now
        };
        actor = await transaction.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
        var committed = session.Commit(lease, Permission.ManageUsers, actor, () =>
        {
            token.ThrowIfCancellationRequested();
            transaction.Commit(receipt, [audit], token);
            return resultDetails;
        });
        if (request.Id == lease.User.UserId && securityChanged) session.InvalidateIfCurrent(lease);
        return committed;
    }

    private static AppUserDetails Details(AppUser user) =>
        new(user.Id, user.Revision, user.LoginName, user.DisplayNameRaw, user.Role, user.Status, user.SecurityVersion, user.LockoutUntilUtc);

    private static UseCaseException InvalidReceipt() => new("DATASET_INVALID", "保存済みの操作結果を確認できません。");
}

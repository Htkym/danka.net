using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public sealed partial class AdminSecurityService
{
    public ValueTask<AppUserDetails> UnlockAsync(UnlockAppUser request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Reason, "解除理由", 2048, required: true);
        return new WorkspaceExecutor(transactions, session, clock).ExecuteAsync<UnlockAppUser, AppUserDetails>(request.OperationId,
            "Security.Unlock.v1", Permission.ManageUsers, request, async (operation, input, token) =>
            {
                var admin = operation.Transaction.Admin;
                var account = await admin.FindUserAsync(input.UserId, token).ConfigureAwait(false);
                if (account is null || account.Revision != input.ExpectedRevision)
                    throw new UseCaseException("CONFLICT", "利用者の情報を読み直してください。");
                if (account.LockoutUntilUtc is not { } until || until <= operation.Time)
                    throw new UseCaseException("NOT_LOCKED_OUT", "この利用者はロックアウトされていません。");
                var before = Details(account);
                account.FailedAttemptCount = 0;
                account.LockoutUntilUtc = null;
                admin.Update(account);
                var after = Details(account) with { Revision = checked(account.Revision + 1) };
                operation.Audit(nameof(AppUser), account.Id, "Unlock", input.Reason, new { before, after });
                return after;
            }, cancellationToken);
    }

    public async ValueTask<long> ChangeOwnPasswordAsync(ChangeOwnPassword request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OperationId == Guid.Empty) throw new UseCaseException("OPERATION_INVALID", "設定を開き直してください。");
        var lease = session.Capture(Permission.Read);
        var id = lease.User.UserId;
        const string kind = "Security.ChangeOwnPassword.v1";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        await using var transaction = await transactions.BeginAsync(token).ConfigureAwait(false);
        var actor = await transaction.ReadUserAccessAsync(id, token).ConfigureAwait(false);
        session.Commit(lease, Permission.Read, actor, static () => true);
        var user = await transaction.Admin.FindUserAsync(id, token).ConfigureAwait(false) ?? throw InvalidReceipt();
        var receipt = await transaction.FindReceiptAsync(request.OperationId, token).ConfigureAwait(false);
        var digest = Convert.ToHexString(SHA256.HashData(id.ToByteArray()));
        session.EnsureCurrent(lease);
        token.ThrowIfCancellationRequested();
        if (receipt is not null)
        {
            if (receipt.ActorUserId != id || receipt.OperationKind != kind || receipt.RequestDigest != digest)
                throw Mismatch();
            if (receipt.ResultReferenceJson == "0") throw InvalidCurrent();
            if (receipt.ResultReferenceJson != JsonSerializer.Serialize(user.SecurityVersion) ||
                !passwords.Matches(user, request.NewPassword)) throw Mismatch();
            token.ThrowIfCancellationRequested();
            return session.Commit(lease, Permission.Read, actor, () => user.SecurityVersion);
        }

        var now = clock.GetUtcNow();
        if (user.LockoutUntilUtc > now) throw InvalidCurrent();
        var verified = passwords.Matches(user, request.CurrentPassword);
        if (verified)
        {
            if (request.CurrentPassword == request.NewPassword)
                throw new UseCaseException("PASSWORD_POLICY", "現在と異なるパスワードを入力してください。");
            user.CredentialHash = passwords.Hash(user, request.NewPassword);
            user.CredentialProfileVersion = 1;
            user.CredentialUpdatedAtUtc = now;
            user.SecurityVersion = checked(user.SecurityVersion + 1);
            user.LockoutUntilUtc = null;
            user.FailedAttemptCount = 0;
        }
        else user.RecordFailedAttempt(now);

        transaction.Admin.Update(user);
        actor = await transaction.ReadUserAccessAsync(id, token).ConfigureAwait(false);
        receipt = new OperationReceipt
        {
            ActorUserId = id, OperationId = request.OperationId, OperationKind = kind, RequestDigest = digest,
            ResultReferenceJson = JsonSerializer.Serialize(verified ? user.SecurityVersion : 0L), CommittedAtUtc = now
        };
        var audit = new AuditEvent
        {
            Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = id, OperationId = request.OperationId,
            OccurredAtUtc = now, EntityType = nameof(AppUser), EntityId = id,
            Action = verified ? "ChangeOwnPassword" : "AuthenticationFailed",
            BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, user.FailedAttemptCount, user.LockoutUntilUtc })
        };
        void Commit() => transaction.Commit(receipt, [audit], token);
        if (!verified)
        {
            session.Commit(lease, Permission.Read, actor, () => { Commit(); return true; });
            if (user.LockoutUntilUtc > now) session.InvalidateIfCurrent(lease);
            throw InvalidCurrent();
        }
        session.CommitPasswordChange(lease, actor, user.SecurityVersion, Commit);
        return user.SecurityVersion;

        static UseCaseException InvalidCurrent() => new("CURRENT_PASSWORD_INVALID", "現在のパスワードを確認してください。");
        static UseCaseException Mismatch() => new("OPERATION_MISMATCH", "保存済みの変更と一致しません。入力を確認してください。");
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Security;

public sealed class SqliteAuthenticationGateway : IAuthenticationGateway, IDisposable
{
    private readonly EncryptedDatasetDatabase database;
    private readonly PasswordCredentials passwords;
    private readonly TimeProvider clock;
    private readonly SemaphoreSlim attempts = new(1);
    private readonly AppUser dummyUser;

    public SqliteAuthenticationGateway(EncryptedDatasetDatabase database, PasswordCredentials passwords, TimeProvider? timeProvider = null)
    {
        this.database = database;
        this.passwords = passwords;
        clock = timeProvider ?? TimeProvider.System;
        dummyUser = new AppUser();
        dummyUser.CredentialHash = passwords.Hash(dummyUser, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    public async ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken)
    {
        var normalized = NormalizeLogin(loginName);
        await attempts.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = database.OpenContext();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var user = await db.Set<AppUser>().SingleOrDefaultAsync(value => value.NormalizedLoginName == normalized, cancellationToken).ConfigureAwait(false);
            if (user is null || user.Status != UserStatus.Active)
            {
                _ = passwords.Verify(dummyUser, password);
                return null;
            }
            var now = clock.GetUtcNow();
            if (user.LockoutUntilUtc is { } until && until > now) return null;
            var verified = passwords.Verify(user, password);
            cancellationToken.ThrowIfCancellationRequested();
            if (verified == PasswordVerificationResult.Failed)
            {
                user.FailedAttemptCount = user.LockoutUntilUtc is not null ? 1 : checked(user.FailedAttemptCount + 1);
                user.LockoutUntilUtc = user.FailedAttemptCount >= 5 ? now.AddMinutes(5) : null;
            }
            else
            {
                user.FailedAttemptCount = 0;
                user.LockoutUntilUtc = null;
                if (verified == PasswordVerificationResult.SuccessRehashNeeded)
                {
                    user.CredentialHash = passwords.UpgradeVerifiedHash(user, password);
                    user.CredentialProfileVersion = 1;
                    user.CredentialUpdatedAtUtc = now;
                }
            }
            var metadata = await db.Set<DatasetMetadata>().SingleAsync(cancellationToken).ConfigureAwait(false);
            metadata.ContentChangeSequence = checked(metadata.ContentChangeSequence + 1);
            db.Add(new AuditEvent
            {
                Id = Guid.NewGuid(), ActorKind = ActorKind.System, OccurredAtUtc = now, OperationId = Guid.NewGuid(),
                EntityType = nameof(AppUser), EntityId = user.Id,
                Action = verified == PasswordVerificationResult.Failed ? "AuthenticationFailed" : "CredentialsVerified",
                BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, user.FailedAttemptCount, user.LockoutUntilUtc })
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return verified == PasswordVerificationResult.Failed ? null : new UserAccess(user.Id, user.DisplayNameRaw, user.Role, user.Status, user.SecurityVersion);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new UseCaseException("CONFLICT", "利用者情報が変更されました。もう一度ログインしてください。");
        }
        finally { attempts.Release(); }
    }

    public static string NormalizeLogin(string loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName) || loginName.Length > 128)
            throw new UseCaseException("LOGIN_INVALID", "利用者名は1文字以上、128文字以下で入力してください。");
        try { return loginName.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant(); }
        catch (ArgumentException) { throw new UseCaseException("LOGIN_INVALID", "利用者名の文字を確認してください。"); }
    }

    public void Dispose() => attempts.Dispose();
}

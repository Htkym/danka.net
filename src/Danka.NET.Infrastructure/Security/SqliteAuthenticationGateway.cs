using System.Security.Cryptography;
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
    private static readonly Lazy<string> DummyHash = new(() =>
        new PasswordCredentials().Hash(new AppUser(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));

    public SqliteAuthenticationGateway(EncryptedDatasetDatabase database, PasswordCredentials passwords, TimeProvider? timeProvider = null)
    {
        this.database = database;
        this.passwords = passwords;
        clock = timeProvider ?? TimeProvider.System;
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
                _ = passwords.Verify(new AppUser { CredentialHash = DummyHash.Value }, password);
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
            return verified == PasswordVerificationResult.Failed ? null : await ReadAccessAsync(db, user, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new UseCaseException("CONFLICT", "利用者情報が変更されました。もう一度ログインしてください。");
        }
        finally { attempts.Release(); }
    }

    public async ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken)
    {
        await attempts.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = database.OpenVerifiedConnection();
            using var transaction = connection.BeginTransaction(deferred: false);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                SELECT u.Id, u.DisplayNameRaw, u.SecurityVersion, p.AutoLockMinutes, p.Revision
                FROM AppUser u CROSS JOIN ProtectionSettings p
                WHERE u.Role = 'Administrator' AND u.Status = 'Active' AND p.Singleton = 1
                ORDER BY u.CreatedAtUtc, u.Id LIMIT 1
                """;
            UserAccess access;
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read()) return null;
                access = new UserAccess(reader.GetGuid(0), reader.GetString(1), UserRole.Administrator, UserStatus.Active, reader.GetInt64(2))
                {
                    AutoLockMinutes = reader.GetInt32(3),
                    ProtectionSettingsRevision = reader.GetInt64(4)
                };
            }
            cancellationToken.ThrowIfCancellationRequested();
            command.CommandText = """
                UPDATE DatasetMetadata SET ContentChangeSequence = ContentChangeSequence + 1
                WHERE Singleton = 1 AND ContentChangeSequence < 9223372036854775807;
                INSERT INTO AuditEvent (Id, ActorKind, OccurredAtUtc, OperationId, EntityType, EntityId, Action, BeforeAfterJson)
                VALUES ($id, 'System', $now, $operation, 'AppUser', $user, 'AutomaticSignIn', '{"formatVersion":1}');
                """;
            command.Parameters.AddWithValue("$id", Guid.NewGuid());
            command.Parameters.AddWithValue("$now", clock.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$operation", Guid.NewGuid());
            command.Parameters.AddWithValue("$user", access.UserId);
            if (command.ExecuteNonQuery() != 2) throw new UseCaseException("CONFLICT", "利用者情報を確認できません。");
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return access;
        }
        finally { attempts.Release(); }
    }

    private static async Task<UserAccess> ReadAccessAsync(DankaDbContext db, AppUser user, CancellationToken cancellationToken)
    {
        var settings = await db.Set<ProtectionSettings>().SingleAsync(cancellationToken).ConfigureAwait(false);
        return new UserAccess(user.Id, user.DisplayNameRaw, user.Role, user.Status, user.SecurityVersion)
        {
            AutoLockMinutes = settings.AutoLockMinutes,
            ProtectionSettingsRevision = settings.Revision
        };
    }

    public static string NormalizeLogin(string loginName) => LoginNames.Normalize(loginName);

    public void Dispose() => attempts.Dispose();
}

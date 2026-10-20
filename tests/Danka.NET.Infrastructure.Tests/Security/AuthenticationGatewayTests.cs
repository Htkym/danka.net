using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Danka.NET.Infrastructure.Tests.Security;

public sealed class AuthenticationGatewayTests : IDisposable
{
    private const string Password = "Fixture-Password-Only-123!";
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Danka.NET.AuthTests", Guid.NewGuid().ToString("N"));
    private readonly DatasetKeys keys = DatasetKeys.Create(Guid.NewGuid());
    private readonly PasswordCredentials passwords = new();
    private readonly FakeTimeProvider clock = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
    private readonly EncryptedDatasetDatabase database;
    private readonly Guid userId = Guid.NewGuid();

    public AuthenticationGatewayTests()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "data.db");
        using (var connection = EncryptedSqlite.Open(path, keys.DatabaseKey, true))
        using (var db = new DankaDbContext(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, clock))
        {
            db.Database.EnsureCreated();
            var user = new AppUser { Id = userId, LoginName = "fixture", NormalizedLoginName = "FIXTURE", DisplayNameRaw = "架空管理者", Role = UserRole.Administrator, CredentialUpdatedAtUtc = clock.GetUtcNow() };
            user.CredentialHash = passwords.Hash(user, Password);
            db.AddRange(user, new DatasetMetadata { DatasetId = keys.DatasetId, TempleNameRaw = "架空寺院", IsDemo = true },
                new ProtectionSettings { Id = Guid.NewGuid(), RecoveryKeyId = keys.KeyId });
            db.SaveChanges();
        }
        database = new EncryptedDatasetDatabase(path, keys, clock);
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task SavedAutoLockMinutesApplyToNewLogin()
    {
        using (var db = database.OpenContext())
        {
            db.Set<ProtectionSettings>().Single().AutoLockMinutes = 2;
            db.SaveChanges();
        }
        using var gateway = new SqliteAuthenticationGateway(database, passwords, clock);
        using var session = new AuthenticationSession(gateway, clock);
        await session.SignInAsync("fixture", Password);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(session.Current);
    }

    [Fact, Trait("Acceptance", "T-AUTH-03")]
    public async Task FailureCountLockoutAndSuccessfulResetSurviveNewGatewayInstances()
    {
        using (var gateway = new SqliteAuthenticationGateway(database, passwords, clock))
            for (var attempt = 0; attempt < 5; attempt++) Assert.Null(await gateway.AuthenticateAsync("fixture", "wrong-password", default));
        using var reopened = new SqliteAuthenticationGateway(database, passwords, clock);
        Assert.Null(await reopened.AuthenticateAsync("fixture", Password, default));
        using (var db = database.OpenContext())
        {
            var user = db.Set<AppUser>().Single();
            Assert.Equal(5, user.FailedAttemptCount);
            Assert.Equal(clock.GetUtcNow().AddMinutes(5), user.LockoutUntilUtc);
            Assert.Equal(5, db.Set<AuditEvent>().Count());
            Assert.Equal(5, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
        }
        clock.Advance(TimeSpan.FromMinutes(5));
        var access = await reopened.AuthenticateAsync(" ｆｉｘｔｕｒｅ ", Password, default);
        Assert.NotNull(access); Assert.Equal(userId, access.UserId);
        using var actual = database.OpenContext();
        Assert.Equal(0, actual.Set<AppUser>().Single().FailedAttemptCount);
        Assert.Null(actual.Set<AppUser>().Single().LockoutUntilUtc);
        var events = actual.Set<AuditEvent>().ToArray();
        Assert.Equal(6, events.Length);
        Assert.All(events, item => { Assert.DoesNotContain(Password, item.BeforeAfterJson); Assert.DoesNotContain("CredentialHash", item.BeforeAfterJson); });
    }

    [Fact, Trait("Acceptance", "T-AUTH-03")]
    public async Task UnknownDisabledOrCanceledAuthenticationDoesNotCreateAUserOrSession()
    {
        using var gateway = new SqliteAuthenticationGateway(database, passwords, clock);
        Assert.Null(await gateway.AuthenticateAsync("missing", Password, default));
        using (var db = database.OpenContext())
        {
            db.Set<AppUser>().Single().Status = UserStatus.Disabled;
            db.SaveChanges();
        }
        Assert.Null(await gateway.AuthenticateAsync("fixture", Password, default));
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gateway.AuthenticateAsync("fixture", Password, canceled.Token).AsTask());
        using var check = database.OpenContext();
        Assert.Single(check.Set<AppUser>()); Assert.Empty(check.Set<AuditEvent>());
    }

    [Fact, Trait("Acceptance", "T-AUTH-03")]
    public async Task SeparateGatewayInstancesCannotLoseCountedWrongPasswordAttempts()
    {
        using var first = new SqliteAuthenticationGateway(database, passwords, clock);
        using var second = new SqliteAuthenticationGateway(database, passwords, clock);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, 10).Select(index => Task.Run(async () =>
        {
            await start.Task;
            return await (index % 2 == 0 ? first : second).AuthenticateAsync("fixture", "wrong-password", default);
        })).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(requests);
        Assert.All(results, Assert.Null);
        using var actual = database.OpenContext();
        Assert.Equal(5, actual.Set<AppUser>().Single().FailedAttemptCount);
        Assert.NotNull(actual.Set<AppUser>().Single().LockoutUntilUtc);
        Assert.Equal(5, actual.Set<AuditEvent>().Count());
    }

    [Fact]
    public async Task AutomaticSignInUsesTheEarliestActiveAdministratorAndAuditsTheSessionWithoutTouchingCredentials()
    {
        clock.Advance(TimeSpan.FromMinutes(1));
        using (var db = database.OpenContext())
        {
            foreach (var (login, role) in new[] { ("later", UserRole.Administrator), ("editor", UserRole.Editor) })
                db.Add(new AppUser { Id = Guid.NewGuid(), LoginName = login, NormalizedLoginName = login.ToUpperInvariant(), DisplayNameRaw = "架空利用者", Role = role, CredentialHash = "unused", CredentialUpdatedAtUtc = clock.GetUtcNow() });
            db.SaveChanges();
        }
        using var gateway = new SqliteAuthenticationGateway(database, passwords, clock);
        var access = await gateway.AuthenticateAutomaticallyAsync(default);
        Assert.NotNull(access);
        Assert.Equal(userId, access.UserId); Assert.Equal(UserRole.Administrator, access.Role);
        using (var db = database.OpenContext())
        {
            var audit = Assert.Single(db.Set<AuditEvent>());
            Assert.Equal("AutomaticSignIn", audit.Action); Assert.Equal(userId, audit.EntityId);
            Assert.Equal(0, db.Set<AppUser>().Single(value => value.Id == userId).FailedAttemptCount);
            foreach (var administrator in db.Set<AppUser>().Where(value => value.Role == UserRole.Administrator)) administrator.Status = UserStatus.Disabled;
            db.SaveChanges();
        }
        Assert.Null(await gateway.AuthenticateAutomaticallyAsync(default));
    }

    [Fact, Trait("Acceptance", "T-AUTH-03")]
    public void CredentialsUseIdentityHashesAndRejectMalformedInputWithoutChangingSecrets()
    {
        using var db = database.OpenContext();
        var user = db.Set<AppUser>().Single();
        Assert.NotEqual(Password, user.CredentialHash);
        Assert.Equal(PasswordVerificationResult.Success, passwords.Verify(user, Password));
        Assert.Equal(PasswordVerificationResult.Failed, passwords.Verify(user, Password + "wrong"));
        Assert.Equal(PasswordVerificationResult.Failed, passwords.Verify(user, "\ud800"));
        Assert.Throws<UseCaseException>(() => passwords.Hash(user, "short"));
        user.CredentialHash = "not-base64";
        Assert.Equal(PasswordVerificationResult.Failed, passwords.Verify(user, Password));
        Assert.Equal(nameof(AppUser), user.ToString());
    }

    [Fact, Trait("Acceptance", "T-SAFE-02"), Trait("Acceptance", "T-SAFE-10")]
    public void OpeningMissingOrMismatchedDataNeverCreatesOrReplacesTheDatabase()
    {
        var missingPath = Path.Combine(directory, "missing.db");
        var missing = new EncryptedDatasetDatabase(missingPath, keys);
        Assert.ThrowsAny<Exception>(() => missing.OpenContext()); Assert.False(File.Exists(missingPath));
        using (var db = database.OpenContext())
        {
            db.Set<DatasetMetadata>().Single().DatasetId = Guid.NewGuid(); db.SaveChanges();
        }
        Assert.Equal("DATASET_INVALID", Assert.Throws<UseCaseException>(() => database.OpenContext()).Code);
        Assert.True(File.Exists(Path.Combine(directory, "data.db")));
    }

    public void Dispose()
    {
        keys.Dispose();
        // This fixture owns this exact random directory; user-selected storage is never deleted.
        Directory.Delete(directory, true);
    }
}

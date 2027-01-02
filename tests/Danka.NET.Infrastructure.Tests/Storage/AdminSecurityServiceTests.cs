using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Storage;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class AdminSecurityServiceTests
{
    private const string Password = "Fixture-password-123!";

    [Theory, Trait("Acceptance", "T-AUTH-09")]
    [InlineData("admin")]
    [InlineData("editor")]
    [InlineData("viewer")]
    public async Task OwnPasswordRotatesOnlyTheCredentialVersionAndRevokesStaleWork(string login)
    {
        using var fixture = new WorkspaceFixture();
        var passwords = new PasswordCredentials();
        await SetPasswordAsync(fixture, passwords, login);
        await fixture.SignInAsync(login);
        var session = fixture.Session;
        var service = new AdminSecurityService(fixture.Transactions, session, passwords, fixture.Clock);
        var old = session.Capture(Permission.Read);
        var change = new ChangeOwnPassword(Guid.NewGuid(), Password, "Changed-password-456!");
        var wrong = change with { OperationId = Guid.NewGuid(), CurrentPassword = "Wrong-password-789!" };
        Assert.Equal("CURRENT_PASSWORD_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.ChangeOwnPasswordAsync(wrong).AsTask())).Code);
        Assert.Equal(old, session.Capture(Permission.Read));
        var version = await service.ChangeOwnPasswordAsync(change);
        var fresh = session.Capture(Permission.Read);
        Assert.Equal(old.SessionId, fresh.SessionId);
        Assert.Equal(old.CancellationToken, fresh.CancellationToken);
        Assert.Equal(old.User with { SecurityVersion = old.User.SecurityVersion + 1 }, fresh.User);
        Assert.Equal(fresh.User.SecurityVersion, version);
        Assert.Throws<UseCaseException>(() => session.EnsureCurrent(old));
        Assert.Equal(version, await service.ChangeOwnPasswordAsync(change));
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.ChangeOwnPasswordAsync(change with { NewPassword = "Another-value-456!" }).AsTask())).Code);
        await new Danka.NET.Application.Ledger.HouseholdService(fixture.Transactions, session, fixture.Clock).ListAsync();
        using (var db = fixture.Database.OpenContext())
        {
            var records = await db.Set<OperationReceipt>().ToListAsync();
            var events = await db.Set<AuditEvent>().ToListAsync();
            Assert.Single(events, e => e.Action == "ChangeOwnPassword");
            var trace = JsonSerializer.Serialize(new { records, events, change });
            Assert.DoesNotContain(Password, trace);
            Assert.DoesNotContain(change.NewPassword, trace);
            Assert.DoesNotContain(wrong.CurrentPassword, trace);
            Assert.DoesNotContain(db.Set<AppUser>().Single(u => u.Id == old.User.UserId).CredentialHash, trace);
        }
        session.Lock();
        using var gateway = new SqliteAuthenticationGateway(fixture.Database, passwords, fixture.Clock);
        Assert.Null(await gateway.AuthenticateAsync(login, Password, default));
        Assert.Equal(old.User.UserId, (await gateway.AuthenticateAsync(login, change.NewPassword, default))!.UserId);
    }

    [Fact, Trait("Acceptance", "T-AUTH-10")]
    public async Task RepeatedFailedVerificationLocksTheAccountUntilAnAdministratorUnlocksIt()
    {
        using var fixture = new WorkspaceFixture();
        var passwords = new PasswordCredentials();
        await SetPasswordAsync(fixture, passwords, "viewer");
        await fixture.SignInAsync("viewer");
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, passwords, fixture.Clock);
        for (int i = 0; i < 5; i++)
        {
            var attempt = new ChangeOwnPassword(Guid.NewGuid(), "wrong", "new-password-456!");
            await Assert.ThrowsAsync<UseCaseException>(() => service.ChangeOwnPasswordAsync(attempt).AsTask());
            await Assert.ThrowsAsync<UseCaseException>(() => service.ChangeOwnPasswordAsync(attempt).AsTask());
            if (i < 4) Assert.NotNull(fixture.Session.Current);
        }
        Assert.Null(fixture.Session.Current);
        using var gateway = new SqliteAuthenticationGateway(fixture.Database, passwords, fixture.Clock);
        Assert.Null(await gateway.AuthenticateAsync("viewer", Password, default));
        await fixture.SignInAsync();
        var target = Assert.Single(await service.GetUsersAsync(), u => u.Id == fixture.ViewerId);
        Assert.True(target.LockoutUntilUtc > fixture.Clock.GetUtcNow());
        var restore = new UnlockAppUser(Guid.NewGuid(), target.Id, target.Revision);
        await fixture.SignInAsync("editor");
        await Assert.ThrowsAsync<UseCaseException>(() => service.UnlockAsync(restore).AsTask());
        await fixture.SignInAsync();
        var unlocked = await service.UnlockAsync(restore);
        Assert.Null(unlocked.LockoutUntilUtc);
        Assert.Equal(unlocked, await service.UnlockAsync(restore));
        Assert.Equal(target.Id, (await gateway.AuthenticateAsync("viewer", Password, default))!.UserId);
        using var db = fixture.Database.OpenContext();
        Assert.Single(db.Set<AuditEvent>().Where(e => e.Action == "Unlock"));
    }

    [Fact]
    public async Task AutoSavePreservesOriginalAndFinalValuesAcrossRetriesAndSeparatesManualAndOtherEditors()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var service = new PersonService(fixture.Transactions, fixture.Session, fixture.Clock);
        var id = Guid.NewGuid();
        var saved = await service.SaveAsync(new(Guid.NewGuid(), id, 0, new("原本")));
        async Task Edit(string name)
        {
            var request = new SavePerson(Guid.NewGuid(), id, saved.Revision, new(name));
            saved = await service.SaveAsync(request);
            Assert.Equal(saved, await service.SaveAsync(request));
        }

        using (AutoSaveScope.Enter())
        {
            await Edit("途中");
            fixture.Clock.Advance(TimeSpan.FromSeconds(60));
            await Edit("確定");
            fixture.Clock.Advance(TimeSpan.FromSeconds(61));
            await Edit("別の編集");
            await fixture.SignInAsync("editor");
            await Edit("担当交代");
        }
        await Edit("手動");
        using (AutoSaveScope.Enter()) await Edit("再開");
        using var db = fixture.Database.OpenContext();
        var edits = await db.Set<AuditEvent>().Where(e => e.EntityId == id && e.Action == "Update")
            .OrderBy(e => e.Sequence).ToArrayAsync();
        Assert.Equal(5, edits.Length);
        using var json = JsonDocument.Parse(edits[0].BeforeAfterJson);
        var delta = json.RootElement.GetProperty("changes");
        Assert.Equal("原本", delta.GetProperty("before").GetProperty("NameRaw").GetString());
        Assert.Equal("確定", delta.GetProperty("after").GetProperty("NameRaw").GetString());
        Assert.Equal(fixture.EditorId, edits[2].ActorUserId);
        Assert.Equal("再開", (await service.GetAsync(id))!.Input.NameRaw);
    }

    [Fact]
    public async Task WarningThresholdMovesOnlyWhenTheUserInteracts()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var session = fixture.Session;
        fixture.Clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(TimeSpan.FromMinutes(1), session.TimeUntilLock);
        fixture.Clock.Advance(TimeSpan.FromSeconds(50));
        Assert.Equal(TimeSpan.FromSeconds(10), session.TimeUntilLock);
        session.RecordActivity();
        Assert.Equal(TimeSpan.FromMinutes(10), session.TimeUntilLock);
        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(session.TimeUntilLock);
        Assert.Null(session.Current);
    }

    private static async Task SetPasswordAsync(WorkspaceFixture fixture, PasswordCredentials passwords, string login)
    {
        using var db = fixture.Database.OpenContext();
        var account = db.Set<AppUser>().Single(u => u.LoginName == login);
        account.CredentialHash = passwords.Hash(account, Password);
        db.Add(new ProtectionSettings { Id = Guid.NewGuid(), RecoveryKeyId = Guid.NewGuid() });
        await db.SaveChangesAsync();
    }

    [Fact, Trait("Acceptance", "T-AUTH-08")]
    public async Task AuditPagesCoverAllEventsWithoutRepeatingOrExposingCredentials()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        using (var db = fixture.Database.OpenContext())
        {
            for (var index = 0; index < 55; index++)
                db.Add(new AuditEvent { Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = fixture.AdministratorId,
                    OperationId = Guid.NewGuid(), EntityType = nameof(AppUser), EntityId = Guid.NewGuid(), Action = "Test",
                    BeforeAfterJson = "{\"CredentialHash\":\"secret-hash\",\"displayName\":\"架空\"}" });
            db.SaveChanges();
        }
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var first = await service.GetAuditEventsAsync(new GetAuditEvents());
        var second = await service.GetAuditEventsAsync(new GetAuditEvents(first[^1].Sequence));
        Assert.Equal(50, first.Count);
        Assert.Equal(5, second.Count);
        Assert.Equal(55, first.Concat(second).Select(value => value.Sequence).Distinct().Count());
        Assert.DoesNotContain(first.Concat(second), value => value.ChangesJson.Contains("secret-hash", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AuditRangeAndActorApplyBeforePagingAndRespectLocalDayBoundaries()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var day = new DateOnly(2025, 1, 12);
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local)).ToUniversalTime();
        using (var db = fixture.Database.OpenContext())
        {
            foreach (var time in new[] { start.AddSeconds(-1), start, start.AddHours(23).AddMinutes(59), start.AddDays(1) })
                foreach (var actor in new[] { fixture.AdministratorId, fixture.EditorId })
                    db.Add(new AuditEvent
                    {
                        Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = actor, OperationId = Guid.NewGuid(),
                        OccurredAtUtc = time, EntityType = nameof(Person), EntityId = Guid.NewGuid(), Action = "Update"
                    });
            await db.SaveChangesAsync();
        }
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var filter = new AuditConditions("", day, day, ActorKind.User, fixture.EditorId, "Person", "Update");
        var first = Assert.Single(await service.GetAuditEventsAsync(new(null, 1, filter)));
        var second = Assert.Single(await service.GetAuditEventsAsync(new(first.Sequence, 1, filter)));
        Assert.NotEqual(first.Sequence, second.Sequence);
        Assert.Equal(start, second.OccurredAtUtc);
        Assert.Equal(fixture.EditorId, first.ActorUserId);
        Assert.Empty(await service.GetAuditEventsAsync(new(second.Sequence, 1, filter)));
        Assert.Single(await service.GetAuditEventsAsync(new(Conditions: filter with { Time = "2025/01/12 23" })));
        Assert.Empty(await service.GetAuditEventsAsync(new(Conditions: filter with { Entity = "PersonSearchAlias" })));
        Assert.Empty(await service.GetAuditEventsAsync(new(Conditions: filter with { Action = "UpdateStatus" })));
        Assert.Contains("Person", (await service.GetAuditOptionsAsync()).Entities);
        await fixture.SignInAsync("viewer");
        await Assert.ThrowsAsync<UseCaseException>(() => service.GetAuditOptionsAsync().AsTask());
    }

    [Fact]
    public async Task LastAdministratorCannotBeDisabledUntilAnotherAdministratorExists()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var administrator = Assert.Single(await service.GetUsersAsync(), value => value.Id == fixture.AdministratorId);
        var rejected = new SaveAppUser(Guid.NewGuid(), administrator.Id, administrator.Revision, administrator.LoginName,
            administrator.DisplayName, UserRole.Viewer, UserStatus.Active, null);
        Assert.Equal("LAST_ADMINISTRATOR", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(rejected).AsTask())).Code);
        Assert.Equal("LAST_ADMINISTRATOR", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(
            new SaveAppUser(Guid.NewGuid(), administrator.Id, administrator.Revision, administrator.LoginName,
                administrator.DisplayName, UserRole.Administrator, UserStatus.Disabled, null)).AsTask())).Code);

        var successorId = Guid.NewGuid();
        await service.SaveUserAsync(new SaveAppUser(Guid.NewGuid(), successorId, 0, "successor", "後任管理者",
            UserRole.Administrator, UserStatus.Active, Password));
        var changed = await service.SaveUserAsync(rejected);
        Assert.Equal(UserRole.Viewer, changed.Role);
        Assert.Null(fixture.Session.Current);
        using var db = fixture.Database.OpenContext();
        Assert.Equal(UserRole.Administrator, db.Set<AppUser>().Single(value => value.Id == successorId).Role);
        Assert.Equal(UserRole.Viewer, db.Set<AppUser>().Single(value => value.Id == fixture.AdministratorId).Role);
    }

    [Fact]
    public async Task ReceiptReplayChecksPasswordAndCurrentTargetStateWithoutSavingSecrets()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var id = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var create = new SaveAppUser(operationId, id, 0, "test-user", "試験利用者", UserRole.Editor, UserStatus.Active, Password);
        var first = await service.SaveUserAsync(create);
        Assert.Equal(first, await service.SaveUserAsync(create));
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(
            new SaveAppUser(operationId, id, 0, "test-user", "試験利用者", UserRole.Editor, UserStatus.Active,
                "Different-password-456!")).AsTask())).Code);

        var second = await service.SaveUserAsync(new SaveAppUser(Guid.NewGuid(), id, first.Revision, "test-user", "別表示名",
            UserRole.Editor, UserStatus.Active, null));
        var third = await service.SaveUserAsync(new SaveAppUser(Guid.NewGuid(), id, second.Revision, "test-user", "試験利用者",
            UserRole.Editor, UserStatus.Active, null));
        Assert.Equal(first.DisplayName, third.DisplayName);
        Assert.Equal("USER_STATE_CHANGED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(create).AsTask())).Code);

        using var db = fixture.Database.OpenContext();
        var user = db.Set<AppUser>().Single(value => value.Id == id);
        Assert.NotEqual(Password, user.CredentialHash);
        var receipt = db.Set<OperationReceipt>().Single(value => value.OperationId == operationId);
        Assert.DoesNotContain(Password, receipt.ResultReferenceJson);
        Assert.DoesNotContain("CredentialHash", receipt.ResultReferenceJson);
        var audit = db.Set<AuditEvent>().Single(value => value.OperationId == operationId);
        Assert.DoesNotContain(Password, audit.BeforeAfterJson);
        Assert.DoesNotContain("CredentialHash", audit.BeforeAfterJson);
        Assert.DoesNotContain(Password, JsonSerializer.Serialize(create));
        Assert.DoesNotContain(Password, create.ToString());
        Assert.Equal("VALIDATION_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(
            new SaveAppUser(Guid.NewGuid(), Guid.NewGuid(), 0, "invalid", "不正", (UserRole)99,
                UserStatus.Active, Password)).AsTask())).Code);
    }

    [Fact]
    public async Task DemotedActorCannotReplayAndNonAdministratorCannotReadAudit()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var create = new SaveAppUser(Guid.NewGuid(), Guid.NewGuid(), 0, "audit-user", "監査対象",
            UserRole.Viewer, UserStatus.Active, Password);
        await service.SaveUserAsync(create);
        Assert.NotEmpty(await service.GetAuditEventsAsync(new GetAuditEvents()));
        using (var db = fixture.Database.OpenContext())
        {
            var actor = db.Set<AppUser>().Single(value => value.Id == fixture.AdministratorId);
            actor.Role = UserRole.Viewer;
            actor.SecurityVersion++;
            db.SaveChanges();
        }
        Assert.Equal("SESSION_EXPIRED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(create).AsTask())).Code);
        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.GetAuditEventsAsync(new GetAuditEvents()).AsTask())).Code);
    }
}

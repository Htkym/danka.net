using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class AdminSecurityServiceTests
{
    private const string Password = "Fixture-password-123!";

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
    public async Task LastAdministratorCannotBeDisabledUntilAnotherAdministratorExists()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var administrator = Assert.Single(await service.GetUsersAsync(), value => value.Id == fixture.AdministratorId);
        var rejected = new SaveAppUser(Guid.NewGuid(), administrator.Id, administrator.Revision, administrator.LoginName,
            administrator.DisplayName, UserRole.Viewer, UserStatus.Active, null, "管理者引継ぎ");
        Assert.Equal("LAST_ADMINISTRATOR", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(rejected).AsTask())).Code);
        Assert.Equal("LAST_ADMINISTRATOR", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(
            new SaveAppUser(Guid.NewGuid(), administrator.Id, administrator.Revision, administrator.LoginName,
                administrator.DisplayName, UserRole.Administrator, UserStatus.Disabled, null, "管理者引継ぎ")).AsTask())).Code);

        var successorId = Guid.NewGuid();
        await service.SaveUserAsync(new SaveAppUser(Guid.NewGuid(), successorId, 0, "successor", "後任管理者",
            UserRole.Administrator, UserStatus.Active, Password, "管理者引継ぎ"));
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
        var create = new SaveAppUser(operationId, id, 0, "test-user", "試験利用者", UserRole.Editor, UserStatus.Active, Password, "新規登録");
        var first = await service.SaveUserAsync(create);
        Assert.Equal(first, await service.SaveUserAsync(create));
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveUserAsync(
            new SaveAppUser(operationId, id, 0, "test-user", "試験利用者", UserRole.Editor, UserStatus.Active,
                "Different-password-456!", "新規登録")).AsTask())).Code);

        var second = await service.SaveUserAsync(new SaveAppUser(Guid.NewGuid(), id, first.Revision, "test-user", "別表示名",
            UserRole.Editor, UserStatus.Active, null, "改名"));
        var third = await service.SaveUserAsync(new SaveAppUser(Guid.NewGuid(), id, second.Revision, "test-user", "試験利用者",
            UserRole.Editor, UserStatus.Active, null, "再改名"));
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
                UserStatus.Active, Password, "検証")).AsTask())).Code);
    }

    [Fact]
    public async Task DemotedActorCannotReplayAndNonAdministratorCannotReadAudit()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var service = new AdminSecurityService(fixture.Transactions, fixture.Session, new PasswordCredentials(), fixture.Clock);
        var create = new SaveAppUser(Guid.NewGuid(), Guid.NewGuid(), 0, "audit-user", "監査対象",
            UserRole.Viewer, UserStatus.Active, Password, "登録");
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

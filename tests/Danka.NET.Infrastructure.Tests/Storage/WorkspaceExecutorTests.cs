using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class WorkspaceExecutorTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();

    [Fact, Trait("Acceptance", "T-AUTH-01"), Trait("Acceptance", "T-AUTH-06")]
    public async Task DatabaseRoleChangeAfterLeaseCaptureInvalidatesSessionBeforeBusinessWork()
    {
        await fixture.SignInAsync();
        var paused = new PausedFactory(fixture.Transactions);
        var executor = new WorkspaceExecutor(paused, fixture.Session, fixture.Clock);
        var operation = executor.ExecuteAsync<string[], Guid>(Guid.NewGuid(), "Fixture.Create.v1", Permission.EditLedger, new[] { "fixture" },
            (context, input, token) => throw new InvalidOperationException("Business callback must not be reached."), default);
        await paused.Entered.Task;
        using (var db = fixture.Database.OpenContext())
        {
            var user = db.Set<AppUser>().Single(value => value.Id == fixture.AdministratorId);
            user.Role = UserRole.Viewer; user.SecurityVersion++;
            db.SaveChanges();
        }
        paused.Continue.SetResult();
        Assert.Equal("SESSION_EXPIRED", (await Assert.ThrowsAsync<UseCaseException>(() => operation.AsTask())).Code);
        Assert.Null(fixture.Session.Current);
        AssertNoBusinessChanges();
    }

    [Fact, Trait("Acceptance", "T-AUTH-04"), Trait("Acceptance", "T-ARC-03")]
    public async Task LockAfterStagingChangesCancelsAndRollsBackTheEntireOperation()
    {
        await fixture.SignInAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new WorkspaceExecutor(fixture.Transactions, fixture.Session, fixture.Clock);
        var operation = executor.ExecuteAsync(Guid.NewGuid(), "Fixture.Create.v1", Permission.EditLedger, "fixture", async (context, input, token) =>
        {
            var household = new Household { Id = Guid.NewGuid(), DisplayNameRaw = input, SearchKey = input };
            context.Transaction.Households.Add(household);
            context.Audit(nameof(Household), household.Id, "Create", null, new { input });
            entered.SetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            finally { finished.SetResult(); }
            return household.Id;
        }, default);
        await entered.Task;
        fixture.Session.Lock();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.AsTask());
        await finished.Task;
        AssertNoBusinessChanges();
    }

    [Fact, Trait("Acceptance", "T-ARC-03")]
    public async Task AWriteWithoutAnAuditCannotCommit()
    {
        await fixture.SignInAsync();
        var executor = new WorkspaceExecutor(fixture.Transactions, fixture.Session, fixture.Clock);
        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(Guid.NewGuid(), "Fixture.Create.v1", Permission.EditLedger, "fixture", (context, input, token) =>
        {
            var household = new Household { Id = Guid.NewGuid(), DisplayNameRaw = input, SearchKey = input };
            context.Transaction.Households.Add(household);
            return ValueTask.FromResult(household.Id);
        }, default).AsTask());
        AssertNoBusinessChanges();
    }

    [Fact, Trait("Acceptance", "T-ARC-03")]
    public async Task RequestIsFrozenBeforeWaitingForTheDatabase()
    {
        await fixture.SignInAsync();
        var paused = new PausedFactory(fixture.Transactions);
        var executor = new WorkspaceExecutor(paused, fixture.Session, fixture.Clock);
        string[] request = ["提出した値"];
        var operation = executor.ExecuteAsync(Guid.NewGuid(), "Fixture.Create.v1", Permission.EditLedger, request, (context, input, token) =>
        {
            var household = new Household { Id = Guid.NewGuid(), DisplayNameRaw = input[0], SearchKey = input[0] };
            context.Transaction.Households.Add(household);
            context.Audit(nameof(Household), household.Id, "Create", null, new { value = input[0] });
            return ValueTask.FromResult(household.Id);
        }, default);
        await paused.Entered.Task;
        request[0] = "提出後の編集";
        paused.Continue.SetResult();
        var id = await operation;
        using var db = fixture.Database.OpenContext();
        Assert.Equal("提出した値", db.Set<Household>().Single(value => value.Id == id).DisplayNameRaw);
    }

    private void AssertNoBusinessChanges()
    {
        using var db = fixture.Database.OpenContext();
        Assert.Empty(db.Set<Household>()); Assert.Empty(db.Set<AuditEvent>()); Assert.Empty(db.Set<OperationReceipt>());
        Assert.Equal(0, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
    }

    public void Dispose() => fixture.Dispose();

    private sealed class PausedFactory(IWorkspaceTransactionFactory inner) : IWorkspaceTransactionFactory
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<IWorkspaceReadSnapshot> BeginReadAsync(Guid userId, CancellationToken cancellationToken) =>
            inner.BeginReadAsync(userId, cancellationToken);

        public async ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken)
        {
            Entered.SetResult();
            await Continue.Task.WaitAsync(cancellationToken);
            return await inner.BeginAsync(cancellationToken);
        }
    }
}

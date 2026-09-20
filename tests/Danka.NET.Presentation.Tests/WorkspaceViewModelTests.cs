using Danka.NET.Application;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure;
using Danka.NET.Infrastructure.Storage;
using Danka.NET.Presentation;
using Danka.NET.Presentation.People;
using Danka.NET.Presentation.Memorial;
using Microsoft.Extensions.DependencyInjection;
using Zen.Mvvm;

namespace Danka.NET.Tests;

public sealed class WorkspaceViewModelTests
{
    private const string Password = "Presentation-Fixture-Only!";

    [Fact]
    public async Task LockRetainsDraftAndDifferentUserMustDiscardBeforePrivateControlsAppear()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync();
        await fixture.SignInAsync("admin");
        await vm.NewHouseholdCommand.ExecuteAsync();
        vm.HouseholdName = "未保存の架空世帯"; vm.HouseholdNote = "   ";
        await vm.LockCommand.ExecuteAsync();
        Assert.False(vm.IsSignedIn); Assert.True(vm.HasDraft); Assert.Empty(vm.Households);
        await fixture.SignInAsync("admin");
        Assert.Equal("未保存の架空世帯", vm.HouseholdName); Assert.Equal("   ", vm.HouseholdNote);
        await vm.LockCommand.ExecuteAsync();
        fixture.Interaction.Confirm = false;
        await fixture.SignInAsync("editor");
        Assert.False(vm.IsSignedIn); Assert.Null(fixture.Session.Current); Assert.True(vm.HasDraft);
        fixture.Interaction.Confirm = true;
        await fixture.SignInAsync("editor");
        Assert.True(vm.IsSignedIn); Assert.False(vm.HasDraft); Assert.Empty(vm.HouseholdName);
        await vm.NewHouseholdCommand.ExecuteAsync();
        vm.HouseholdName = "保存する架空世帯"; vm.HouseholdNote = "   ";
        await vm.SaveHouseholdCommand.ExecuteAsync();
        Assert.Equal("   ", Assert.Single(vm.Households).Input.NoteRaw);
        Assert.False(vm.HasDraft);
        await vm.LockCommand.ExecuteAsync();
        vm.SearchText = "前の利用者の検索語";
        await fixture.SignInAsync("admin");
        Assert.Empty(vm.HouseholdName); Assert.Null(vm.SelectedHousehold); Assert.Empty(vm.SearchText);
    }

    [Fact]
    public async Task CommittedCreationKeepsRecoveryCodeUntilShownAndDeactivationDrainsPicker()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: false);
        var vm = fixture.ViewModel;
        vm.TempleName = "架空寺院"; vm.AdministratorLogin = "admin"; vm.AdministratorName = "架空管理者";
        vm.SetupPassword = vm.SetupPasswordConfirmation = Password; vm.IsDemo = true;
        fixture.Interaction.FailRecovery = true;
        await Assert.ThrowsAsync<IOException>(() => vm.CreateWorkspaceCommand.ExecuteAsync());
        Assert.True(vm.IsWorkspaceOpen); Assert.True(vm.HasPendingRecoveryCode);
        Assert.Empty(vm.SetupPassword); Assert.Empty(vm.SetupPasswordConfirmation);
        fixture.Interaction.FailRecovery = false;
        fixture.Interaction.AcknowledgeRecovery = false;
        Assert.Equal("RECOVERY_CODE_PENDING", (await Assert.ThrowsAsync<UseCaseException>(() => vm.ShowRecoveryCodeCommand.ExecuteAsync())).Code);
        Assert.True(vm.HasPendingRecoveryCode);
        fixture.Interaction.AcknowledgeRecovery = true;
        Assert.True(await vm.CanLeaveAsync());
        Assert.False(vm.HasPendingRecoveryCode); Assert.Equal(3, fixture.Interaction.RecoveryCalls);
        fixture.Interaction.PickerResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var picking = vm.ChooseDirectoryCommand.ExecuteAsync();
        await fixture.Interaction.PickerStarted.Task;
        var closing = vm.DeactivateAsync();
        Assert.False(closing.IsCompleted);
        fixture.Interaction.PickerResult.SetResult("must-not-replace-the-current-directory");
        await closing;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => picking);
        Assert.Equal(fixture.DirectoryPath, vm.WorkspaceDirectory);
    }

    [Fact]
    public async Task SaveOutsideFilterKeepsCommittedEditorAndRefreshFailureRetriesTheSameOperation()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        await vm.NewHouseholdCommand.ExecuteAsync();
        vm.HouseholdName = "田中家";
        await vm.SaveHouseholdCommand.ExecuteAsync();
        vm.SearchText = "田中"; await vm.GetHouseholdsCommand.ExecuteAsync();
        vm.HouseholdName = "佐藤家"; vm.HouseholdReason = "架空の氏名訂正";
        await vm.SaveHouseholdCommand.ExecuteAsync();
        Assert.Empty(vm.Households); Assert.Equal("佐藤家", vm.HouseholdName);
        Assert.Equal(2, vm.SelectedHousehold!.Revision); Assert.False(vm.HasDraft);
        vm.HouseholdPhone = "00-0000-0000"; vm.HouseholdReason = "架空の電話訂正";
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2;
        await Assert.ThrowsAsync<IOException>(() => vm.SaveHouseholdCommand.ExecuteAsync());
        Assert.Equal(2, vm.SelectedHousehold.Revision); Assert.True(vm.HasDraft);
        await vm.SaveHouseholdCommand.ExecuteAsync();
        Assert.Equal(3, vm.SelectedHousehold!.Revision); Assert.False(vm.HasDraft);
        Assert.Equal("00-0000-0000", vm.HouseholdPhone);
    }

    [Fact]
    public async Task PeopleTabKeepsFailedInputAndRefusesNavigationUntilDraftIsResolved()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is PeopleEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var people = (PeopleEditor)tab.Editor!;
        await people.NewPersonCommand.ExecuteAsync();
        await Assert.ThrowsAsync<UseCaseException>(() => people.SaveCommand.ExecuteAsync());
        people.Name = "架空人物\U000E0100";
        people.BirthDate.IsPresent = true; people.BirthDate.RawText = "旧暦某月";
        await people.SaveCommand.ExecuteAsync();
        Assert.Equal("旧暦某月", Assert.Single(people.People).Input.BirthDate!.RawText);
        people.Note = "再読込失敗後も保持する原文"; people.Reason = "架空訂正";
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2;
        await Assert.ThrowsAsync<IOException>(() => people.SaveCommand.ExecuteAsync());
        await people.SaveCommand.ExecuteAsync();
        Assert.Equal(2, people.SelectedPerson!.Revision); Assert.False(people.HasDraft);
        people.AliasText = "追加前の別名";
        Assert.True(people.HasDraft);
        Assert.False(await vm.SelectTabAsync(vm.Tabs[0])); Assert.Same(people, vm.ActiveEditor); Assert.True(people.IsActive);
        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        Assert.True(await vm.SelectTabAsync(vm.Tabs[0])); Assert.False(people.IsActive);
        Assert.True(await vm.SelectTabAsync(tab)); Assert.True(people.IsActive);
        await people.ToggleTrashCommand.ExecuteAsync();
        await vm.LockCommand.ExecuteAsync(); await fixture.SignInAsync("editor");
        Assert.False(people.IsTrashVisible); Assert.True(people.CanWrite);
    }

    [Fact]
    public async Task MemorialTabCreatesAndConfirmsAnExplicitRuleWithoutLosingSelection()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is MemorialEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var memorial = (MemorialEditor)tab.Editor!;
        Assert.False(memorial.HasDraft);
        await memorial.NewRuleCommand.ExecuteAsync();
        memorial.RuleSetCode = "FIXTURE"; memorial.NameRaw = "架空規則"; memorial.EffectiveFromTargetYear = 2020;
        await memorial.AddRuleItemCommand.ExecuteAsync();
        var item = Assert.Single(memorial.RuleItems); item.ItemCode = "FIRST"; item.Label = "一周忌"; item.YearOffset = 1;
        await memorial.SaveCommand.ExecuteAsync();
        var ruleId = memorial.SelectedRule!.Id;
        memorial.Reason = "架空条件を確認";
        await memorial.ConfirmRuleCommand.ExecuteAsync();
        Assert.Equal(Danka.NET.Domain.Memorial.RuleSetStatus.Confirmed, memorial.SelectedRule!.Snapshot.Status);
        Assert.Equal(ruleId, memorial.SelectedRule.Id); Assert.False(memorial.HasDraft);
        memorial.TargetYear = 2027; await memorial.CalculateCandidatesCommand.ExecuteAsync();
        Assert.Empty(memorial.Candidates); Assert.NotEmpty(memorial.CandidateConditions);
        Assert.True(await vm.SelectTabAsync(vm.Tabs[0])); Assert.False(memorial.IsActive);
    }

    private sealed class Interaction : IWorkspaceInteraction
    {
        internal bool Confirm = true, FailRecovery;
        internal bool AcknowledgeRecovery = true;
        internal UnsavedDecision Unsaved = UnsavedDecision.Cancel;
        internal int RecoveryCalls;
        internal TaskCompletionSource<string?>? PickerResult;
        internal TaskCompletionSource PickerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<string?> ChooseDirectoryAsync(CancellationToken cancellationToken)
        {
            PickerStarted.TrySetResult();
            return PickerResult is null ? null : await PickerResult.Task; // Deliberately ignores cancellation; lifetime must drain it.
        }
        public ValueTask<UnsavedDecision> ConfirmUnsavedAsync(bool canSave, CancellationToken cancellationToken) => new(Unsaved);
        public ValueTask<bool> ConfirmAsync(string title, string message, CancellationToken cancellationToken) => new(Confirm);
        public ValueTask<bool> ShowRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken)
        {
            RecoveryCalls++;
            Assert.False(string.IsNullOrEmpty(recoveryCode));
            if (FailRecovery) throw new IOException("fixture-display-failure");
            return new(AcknowledgeRecovery);
        }
    }

    private sealed class InlineDispatcher : IDispatcher { public void Post(Action action) => action(); }

    private sealed class FailingTransactions(LocalWorkspaceManager inner) : IWorkspaceTransactionFactory
    {
        internal int Calls, FailOnCall;
        public ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken)
        {
            if (++Calls == FailOnCall) throw new IOException("fixture-refresh-failure");
            return inner.BeginAsync(cancellationToken);
        }
    }

    private sealed class UiFixture(ServiceProvider services, AsyncServiceScope scope, string directory, WorkspaceViewModel vm, Interaction interaction) : IAsyncDisposable
    {
        internal string DirectoryPath => directory;
        internal WorkspaceViewModel ViewModel => vm;
        internal Interaction Interaction => interaction;
        internal IAuthenticationSession Session => services.GetRequiredService<IAuthenticationSession>();
        internal FailingTransactions Transactions => services.GetRequiredService<FailingTransactions>();

        internal static async Task<UiFixture> CreateAsync(bool seed, bool editors = false)
        {
            var directory = Path.Combine(Path.GetTempPath(), "Danka.NET.UiFixtures", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var registrations = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace();
            registrations.AddSingleton<FailingTransactions>();
            registrations.AddSingleton<IWorkspaceTransactionFactory>(provider => provider.GetRequiredService<FailingTransactions>());
            var interaction = new Interaction();
            registrations.AddSingleton<IWorkspaceInteraction>(interaction);
            registrations.AddSingleton<IDispatcher, InlineDispatcher>();
            if (editors)
            {
                registrations.AddScoped<WorkspaceEditor, PeopleEditor>();
                registrations.AddScoped<WorkspaceEditor, MemorialEditor>();
            }
            var services = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
            if (seed)
            {
                var created = await services.GetRequiredService<WorkspaceBootstrap>().CreateAsync(directory, new("架空寺院", true, "admin", "架空管理者", Password));
                using (created.Workspace)
                using (var db = created.Workspace.Database.OpenContext())
                {
                    var admin = db.Set<AppUser>().Single();
                    db.Add(new AppUser { Id = Guid.NewGuid(), LoginName = "editor", NormalizedLoginName = "EDITOR", DisplayNameRaw = "架空編集者", Role = UserRole.Editor, CredentialHash = admin.CredentialHash });
                    db.SaveChanges();
                }
            }
            var scope = services.CreateAsyncScope();
            var vm = new WorkspaceViewModel(scope.ServiceProvider.GetRequiredService<IZendiator>(), services.GetRequiredService<IAuthenticationSession>(),
                services.GetRequiredService<IWorkspaceLifecycle>(), new InlineDispatcher(), interaction, scope.ServiceProvider.GetServices<WorkspaceEditor>()) { WorkspaceDirectory = directory };
            await vm.ActivateAsync();
            return new(services, scope, directory, vm, interaction);
        }

        internal async Task SignInAsync(string login)
        {
            vm.LoginName = login; vm.LoginPassword = Password;
            await vm.SignInCommand.ExecuteAsync();
        }
        public async ValueTask DisposeAsync()
        {
            await vm.DisposeAsync(); await scope.DisposeAsync(); await services.DisposeAsync();
            Directory.Delete(directory, true); // This fixture owns its unique empty starting directory.
        }
    }
}

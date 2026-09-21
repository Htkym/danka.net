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
using Danka.NET.Presentation.Burial;
using Danka.NET.Presentation.Deceased;
using Danka.NET.Presentation.Maps;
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
        Assert.True(memorial.CanExportCsv);
        memorial.TargetYear = 2028;
        Assert.False(memorial.CanExportCsv);
        await Assert.ThrowsAsync<UseCaseException>(() => memorial.ExportCsvCommand.ExecuteAsync());
        memorial.TargetYear = 2027;
        fixture.Interaction.OutputPath = Path.Combine(fixture.DirectoryPath, "年忌.csv");
        await memorial.ExportCsvCommand.ExecuteAsync();
        Assert.True(File.Exists(fixture.Interaction.OutputPath));
        Assert.Contains("ResultKind", await File.ReadAllTextAsync(fixture.Interaction.OutputPath));
        Assert.True(await vm.SelectTabAsync(vm.Tabs[0])); Assert.False(memorial.IsActive);
    }

    [Fact]
    public async Task BurialTabKeepsUncertainSaveAcrossRefreshFailureAndLockWithoutDuplicatingSite()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is BurialEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var burial = (BurialEditor)tab.Editor!;
        await burial.NewSiteCommand.ExecuteAsync();
        burial.SiteName = "架空墓地";
        await burial.NewSiteCommand.ExecuteAsync();
        Assert.Equal("架空墓地", burial.SiteName); // Cancel is the fixture's unsaved decision.
        await burial.ReloadWithConfirmationCommand.ExecuteAsync();
        Assert.Equal("架空墓地", burial.SiteName);
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 3; // Save and GetSites succeed, GetLocations fails.
        await Assert.ThrowsAsync<IOException>(() => burial.SaveSiteCommand.ExecuteAsync());
        burial.SiteName = "結果未確認の変更";
        Assert.Equal("SAVE_STATUS_UNKNOWN", (await Assert.ThrowsAsync<UseCaseException>(() => burial.SaveSiteCommand.ExecuteAsync())).Code);
        burial.SiteName = "架空墓地";
        fixture.Transactions.ExpireOnCall = fixture.Transactions.Calls + 1;
        Assert.Equal("SESSION_EXPIRED", (await Assert.ThrowsAsync<UseCaseException>(() => burial.SaveSiteCommand.ExecuteAsync())).Code);
        await vm.LockCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        Assert.True(await vm.SelectTabAsync(tab));
        Assert.Equal("架空墓地", burial.SiteName);
        await burial.SaveSiteCommand.ExecuteAsync();
        Assert.Single(burial.Sites); Assert.False(burial.HasDraft);
        Assert.False(burial.CanEditLocation); // Root nodes are never editable as ordinary hierarchy nodes.
        await burial.NewSpaceCommand.ExecuteAsync();
        Assert.True(burial.CanEditNumberingScope);
        burial.SpaceCode = "A-01";
        await burial.SaveSpaceCommand.ExecuteAsync();
        Assert.False(burial.CanEditNumberingScope);
    }

    [Fact]
    public async Task DeceasedTabCreatesAndRestoresWithoutAllowingSelfRelationshipOrPersonReplacement()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var peopleTab = vm.Tabs.Single(value => value.Editor is PeopleEditor);
        Assert.True(await vm.SelectTabAsync(peopleTab));
        var people = (PeopleEditor)peopleTab.Editor!;
        await people.NewPersonCommand.ExecuteAsync(); people.Name = "架空故人"; await people.SaveCommand.ExecuteAsync();
        var tab = vm.Tabs.Single(value => value.Editor is DeceasedEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var deceased = (DeceasedEditor)tab.Editor!;
        await deceased.NewDeceasedCommand.ExecuteAsync(); await deceased.SearchPeopleCommand.ExecuteAsync();
        deceased.SelectPerson(Assert.Single(deceased.PersonOptions));
        deceased.SecularName = "架空故人"; deceased.DharmaName = "架空法名";
        deceased.DeathDate.IsPresent = true; deceased.DeathDate.RawText = "没年不詳";
        await deceased.SearchRelatedPeopleCommand.ExecuteAsync(); Assert.Empty(deceased.RelatedPersonOptions);
        await deceased.SaveCommand.ExecuteAsync();
        var id = deceased.SelectedDeceased!.Id;
        Assert.False(deceased.CanSelectPerson);
        deceased.Reason = "架空の誤登録"; await deceased.SetDeceasedDeletedCommand.ExecuteAsync();
        await deceased.ToggleTrashCommand.ExecuteAsync();
        Assert.True(await deceased.SelectDeceasedAsync(Assert.Single(deceased.DeceasedRecords)));
        Assert.False(deceased.CanEditDraft);
        deceased.Reason = "架空の復元"; await deceased.SetDeceasedDeletedCommand.ExecuteAsync();
        await deceased.ToggleTrashCommand.ExecuteAsync();
        Assert.Equal(id, Assert.Single(deceased.DeceasedRecords).Id);
    }

    [Fact]
    public async Task MapTabRetainsTheDraftSiteAcrossLockAndSelectsItsDuplicate()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var burialTab = vm.Tabs.Single(value => value.Editor is BurialEditor);
        Assert.True(await vm.SelectTabAsync(burialTab));
        var burial = (BurialEditor)burialTab.Editor!;
        await burial.NewSiteCommand.ExecuteAsync(); burial.SiteName = "A架空施設"; await burial.SaveSiteCommand.ExecuteAsync();
        await burial.NewSiteCommand.ExecuteAsync(); burial.SiteName = "B架空施設"; await burial.SaveSiteCommand.ExecuteAsync();
        var targetSiteId = burial.SelectedSite!.Id;
        var tab = vm.Tabs.Single(value => value.Editor is MapEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var map = (MapEditor)tab.Editor!;
        Assert.True(await map.SelectSiteAsync(map.Sites.Single(value => value.Id == targetSiteId)));
        await map.NewBlankMapCommand.ExecuteAsync(); map.InternalName = "B施設の架空地図";
        Assert.True(map.CanShowBackgrounds);
        await map.AddRectangleCommand.ExecuteAsync();
        var first = Assert.Single(map.Shapes);
        var width = map.CanvasWidth;
        Assert.False(map.TryUpdateCanvasSize(width: 1)); Assert.Equal(width, map.CanvasWidth); Assert.True(map.HasError);
        await map.AddRectangleCommand.ExecuteAsync();
        var other = map.SelectedShape!.Value.ShapeId;
        map.SelectShape(first); await map.DuplicateSelectedCommand.ExecuteAsync();
        var duplicate = map.SelectedShape!.Value.ShapeId;
        Assert.NotEqual(first.Value.ShapeId, duplicate); Assert.NotEqual(other, duplicate);
        Assert.Null(map.SelectedShape.Value.BurialSpaceId); Assert.Null(map.SelectedShape.Value.VerificationRecordId);
        await vm.LockCommand.ExecuteAsync(); Assert.False(map.CanShowBackgrounds);
        await fixture.SignInAsync("admin");
        Assert.True(await vm.SelectTabAsync(tab));
        Assert.True(map.CanShowBackgrounds);
        Assert.Equal(targetSiteId, map.SelectedSite!.Id); Assert.Equal(3, map.Shapes.Count);
        await map.SaveCommand.ExecuteAsync();
        Assert.Equal(targetSiteId, map.SelectedDocument!.BurialSiteId); Assert.False(map.HasDraft);
    }

    private sealed class Interaction : IWorkspaceInteraction, IWorkspaceFileInteraction
    {
        internal bool Confirm = true, FailRecovery;
        internal bool AcknowledgeRecovery = true;
        internal UnsavedDecision Unsaved = UnsavedDecision.Cancel;
        internal int RecoveryCalls;
        internal TaskCompletionSource<string?>? PickerResult;
        internal TaskCompletionSource PickerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string? OutputPath;
        public ValueTask<PickedImage?> ChooseImageAsync(CancellationToken cancellationToken) => new((PickedImage?)null);
        public ValueTask<string?> ChooseOutputPathAsync(string suggestedName, string extension, CancellationToken cancellationToken) => new(OutputPath);
        public ValueTask<bool> ConfirmGuideAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken) => new(false);
        public ValueTask<bool> ConfirmVisitorBackgroundAsync(ReadOnlyMemory<byte> png, CancellationToken cancellationToken) => new(false);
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
        internal int Calls, FailOnCall, ExpireOnCall;
        public ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken)
        {
            if (++Calls == FailOnCall) throw new IOException("fixture-refresh-failure");
            if (Calls == ExpireOnCall) throw new UseCaseException("SESSION_EXPIRED", "再ログインしてください。");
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
            registrations.AddSingleton<IWorkspaceFileInteraction>(interaction);
            registrations.AddSingleton<IDispatcher, InlineDispatcher>();
            if (editors)
            {
                registrations.AddScoped<WorkspaceEditor, PeopleEditor>();
                registrations.AddScoped<WorkspaceEditor, MemorialEditor>();
                registrations.AddScoped<WorkspaceEditor, BurialEditor>();
                registrations.AddScoped<WorkspaceEditor, DeceasedEditor>();
                registrations.AddScoped<WorkspaceEditor, MapEditor>();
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

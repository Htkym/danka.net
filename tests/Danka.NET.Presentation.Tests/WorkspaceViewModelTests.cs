using Danka.NET.Application;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Application.Settings;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Infrastructure;
using Danka.NET.Infrastructure.Storage;
using Danka.NET.Presentation;
using Danka.NET.Presentation.People;
using Danka.NET.Presentation.Memorial;
using Danka.NET.Presentation.Burial;
using Danka.NET.Presentation.Deceased;
using Danka.NET.Presentation.Maps;
using Danka.NET.Presentation.Protection;
using Danka.NET.Presentation.Settings;
using Danka.NET.Presentation.Security;
using Microsoft.Extensions.DependencyInjection;
using Zen.Mvvm;

namespace Danka.NET.Tests;

public sealed class WorkspaceViewModelTests
{
    private const string Password = "Presentation-Fixture-Only!";

    [Fact, Trait("Acceptance", "T-AUTH-02")]
    public async Task AdministratorScreenCreatesUserAndHidesAuditAfterAccountSwitch()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is AdminEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var admin = (AdminEditor)tab.Editor!;
        await admin.NewUserCommand.ExecuteAsync();
        Assert.True(await admin.SelectUserAsync(null)); // A ListView clearing its selection must not discard a new draft.
        admin.LoginName = "new-user"; admin.DisplayName = "架空利用者"; admin.Password = "Fresh-Presentation-Only!";
        admin.Reason = "登録";
        await admin.SaveCommand.ExecuteAsync();
        Assert.Contains(admin.Users, value => value.LoginName == "new-user");
        Assert.Empty(admin.Password);
        Assert.NotEmpty(admin.AuditEvents);
        Assert.DoesNotContain(admin.AuditEvents, value => value.ChangesJson.Contains("Fresh-Presentation-Only!", StringComparison.Ordinal));

        await vm.LockCommand.ExecuteAsync(); await fixture.SignInAsync("editor");
        Assert.Empty(admin.Users); Assert.Empty(admin.AuditEvents); Assert.Empty(admin.Password);
        await admin.RefreshAsync();
        Assert.False(admin.IsAdministrator);
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task AdministratorSaveRetriesSameReceiptAfterReadFailureAndSameUserLock()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is AdminEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var admin = (AdminEditor)tab.Editor!;
        await admin.NewUserCommand.ExecuteAsync();
        admin.LoginName = "retry-user"; admin.DisplayName = "再試行利用者"; admin.Password = "Retry-Presentation-Only!";
        admin.Reason = "登録";
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2; // Write commits, then the user-list read fails.
        await Assert.ThrowsAsync<IOException>(() => admin.SaveCommand.ExecuteAsync());
        Assert.True(admin.HasPendingUserSave); Assert.Empty(admin.Password);
        var receipt = Assert.Single(fixture.Transactions.CommittedReceipts, value => value.OperationKind == "Security.AppUser.v1");

        await vm.LockCommand.ExecuteAsync();
        Assert.Empty(admin.Users); Assert.Empty(admin.AuditEvents); Assert.Empty(admin.Password);
        await fixture.SignInAsync("admin");
        Assert.Equal("retry-user", admin.LoginName); Assert.Equal("再試行利用者", admin.DisplayName);
        Assert.True(admin.HasPendingUserSave);
        admin.Password = "Retry-Presentation-Only!";
        await admin.SaveCommand.ExecuteAsync();
        Assert.False(admin.HasPendingUserSave); Assert.Empty(admin.Password);
        Assert.Single(fixture.Transactions.CommittedReceipts, value => value.OperationKind == "Security.AppUser.v1");
        Assert.Contains(fixture.Transactions.ReceiptLookups, value => value == receipt.OperationId);
    }

    [Fact, Trait("Acceptance", "T-AUTH-05")]
    public async Task AdministratorDraftSurvivesRejectedDifferentUserSignIn()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is AdminEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var admin = (AdminEditor)tab.Editor!;
        await admin.NewUserCommand.ExecuteAsync();
        admin.LoginName = "unfinished-user"; admin.DisplayName = "未保存の利用者";
        await vm.LockCommand.ExecuteAsync();
        fixture.Interaction.Confirm = false;
        await fixture.SignInAsync("editor");
        Assert.Null(fixture.Session.Current);
        Assert.Equal("unfinished-user", admin.LoginName);
        fixture.Interaction.Confirm = true;
        await fixture.SignInAsync("admin");
        Assert.Equal("未保存の利用者", admin.DisplayName);
        Assert.True(admin.HasDraft);
        await vm.LockCommand.ExecuteAsync();
        await fixture.SignInAsync("editor");
        Assert.False(admin.HasDraft); Assert.Empty(admin.Users); Assert.Empty(admin.AuditEvents);
    }

    [Fact, Trait("Acceptance", "T-AUTH-08")]
    public async Task AdministratorCanCorrectRejectedPasswordWithoutDiscardingOtherInput()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is AdminEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var admin = (AdminEditor)tab.Editor!;
        await admin.NewUserCommand.ExecuteAsync();
        admin.LoginName = "correctable-user"; admin.DisplayName = "修正する利用者"; admin.Password = "short"; admin.Reason = "登録";
        Assert.Equal("PASSWORD_POLICY", (await Assert.ThrowsAsync<UseCaseException>(() => admin.SaveCommand.ExecuteAsync())).Code);
        Assert.False(admin.HasPendingUserSave); Assert.Empty(admin.Password);
        Assert.Equal("correctable-user", admin.LoginName);
        admin.Password = "Corrected-Presentation-Only!";
        await admin.SaveCommand.ExecuteAsync();
        Assert.Contains(admin.Users, value => value.LoginName == "correctable-user");
    }

    [Fact, Trait("Acceptance", "T-AUTH-05")]
    public async Task AdministratorOwnPasswordChangeConfirmsSaveThenRequiresNewLogin()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is AdminEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var admin = (AdminEditor)tab.Editor!;
        Assert.True(await admin.SelectUserAsync(admin.Users.Single(value => value.LoginName == "admin")));
        admin.Password = "Changed-Administrator-Only!"; admin.Reason = "本人のパスワード変更";
        await admin.SaveCommand.ExecuteAsync();
        Assert.Null(fixture.Session.Current);
        Assert.Empty(admin.Password); Assert.False(admin.HasPendingUserSave); Assert.False(admin.HasDraft);
        vm.LoginName = "admin"; vm.LoginPassword = "Changed-Administrator-Only!";
        await vm.SignInCommand.ExecuteAsync();
        Assert.True(admin.IsAdministrator);
    }

    [Fact]
    public async Task DirectorySettingsKeepAnUncertainSaveAndGuardModeChangesAndUserSwitches()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync();
        await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is DirectorySettingsEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var editor = (DirectorySettingsEditor)tab.Editor!;
        await editor.BeginTempleEditCommand.ExecuteAsync();
        editor.TempleName = "架空𠮷野寺"; editor.LookupReason = "表記の訂正";
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2;
        await Assert.ThrowsAsync<IOException>(() => editor.SaveCommand.ExecuteAsync());
        Assert.True(editor.HasDraft);
        fixture.Transactions.ExpireOnCall = fixture.Transactions.Calls + 1;
        await Assert.ThrowsAsync<UseCaseException>(() => editor.SaveCommand.ExecuteAsync());
        Assert.True(editor.HasDraft);
        await editor.SaveCommand.ExecuteAsync();
        Assert.False(editor.HasDraft); Assert.Equal("架空𠮷野寺", editor.TempleName);
        Assert.Single(fixture.Transactions.CommittedReceipts, receipt => receipt.OperationKind == "Directory.TempleName.v1");
        await editor.NewDistrictCommand.ExecuteAsync();
        editor.LookupCode = "N"; editor.LookupLabel = "北地区"; editor.LookupReason = "地区を登録";
        await editor.BeginTempleEditCommand.ExecuteAsync(); // The fixture declines leaving unsaved input.
        Assert.True(editor.IsEditingLookup); Assert.Equal("北地区", editor.LookupLabel);
        await editor.SaveCommand.ExecuteAsync();
        var district = Assert.Single(editor.Lookups);
        Assert.True(await editor.SelectLookupAsync(district));
        editor.LookupLabel = "入力中の地区";
        await vm.LockCommand.ExecuteAsync();
        await fixture.SignInAsync("admin");
        Assert.True(editor.HasDraft); Assert.Equal("入力中の地区", editor.LookupLabel);
        await vm.LockCommand.ExecuteAsync();
        fixture.Interaction.Confirm = true;
        await fixture.SignInAsync("editor");
        Assert.False(editor.CanManageDirectory); Assert.Empty(editor.Lookups); Assert.Empty(editor.LookupLabel);
    }

    [Fact]
    public async Task HouseholdChoicesPersistAndSurviveLockAndInactiveLookupRefresh()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync();
        await fixture.SignInAsync("admin");
        var application = fixture.Application;
        var district = await application.SendAsync(new SaveHouseholdLookup(Guid.NewGuid(), Guid.NewGuid(), 0, LookupKind.District, "N", "北地区", 0, true, "地区登録"));
        var category = await application.SendAsync(new SaveHouseholdLookup(Guid.NewGuid(), Guid.NewGuid(), 0, LookupKind.HouseholdCategory, "A", "一般", 0, true, "区分登録"));
        var householdId = Guid.NewGuid(); var personId = Guid.NewGuid();
        await application.SendAsync(new SaveHousehold(Guid.NewGuid(), householdId, 0, new("架空世帯")));
        await application.SendAsync(new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("絞込対象外の架空世帯")));
        await application.SendAsync(new SavePerson(Guid.NewGuid(), personId, 0, new("架空代表者")) { Households = [new(Guid.NewGuid(), householdId)] });
        await vm.GetHouseholdsCommand.ExecuteAsync();
        Assert.True(await vm.SelectHouseholdAsync(vm.Households.Single(value => value.Id == householdId)));
        Assert.True(vm.SelectHouseholdDistrict(vm.DistrictOptions.Single(value => value.Id == district.Id)));
        Assert.True(vm.SelectHouseholdCategory(vm.CategoryOptions.Single(value => value.Id == category.Id)));
        Assert.True(vm.SelectRepresentativePerson(vm.RepresentativePeople.Single(value => value.Id == personId)));
        vm.HouseholdReason = "所属と代表者の指定";
        await vm.SaveHouseholdCommand.ExecuteAsync();
        var saved = (await application.SendAsync(new GetHousehold(householdId)))!;
        Assert.Equal(district.Id, saved.Input.DistrictId); Assert.Equal(category.Id, saved.Input.CategoryId); Assert.Equal(personId, saved.Input.RepresentativePersonId);
        await application.SendAsync(new SaveHouseholdLookup(Guid.NewGuid(), district.Id, district.Revision, district.Kind, district.Code, district.LabelRaw, district.SortOrder, false, "地区の無効化"));
        await vm.RefreshHouseholdOptionsCommand.ExecuteAsync();
        Assert.False(vm.SelectedHouseholdDistrict!.IsActive);
        vm.SelectDistrictFilter(vm.DistrictOptions.Single(value => value.Id == district.Id));
        vm.SelectCategoryFilter(vm.CategoryOptions.Single(value => value.Id == category.Id));
        await vm.GetHouseholdsCommand.ExecuteAsync();
        Assert.Equal(householdId, Assert.Single(vm.Households).Id);
        vm.HouseholdNote = "ロックを跨ぐ未保存入力";
        await vm.LockCommand.ExecuteAsync();
        await fixture.SignInAsync("admin");
        Assert.Equal("ロックを跨ぐ未保存入力", vm.HouseholdNote);
        Assert.Equal(district.Id, vm.SelectedHouseholdDistrict?.Id);
        Assert.Equal(category.Id, vm.SelectedHouseholdCategory?.Id);
        Assert.Equal(personId, vm.SelectedRepresentativePerson?.Id);
        Assert.Equal(district.Id, vm.SelectedDistrictFilter?.Id);
        Assert.Equal(category.Id, vm.SelectedCategoryFilter?.Id);
        Assert.Equal(householdId, Assert.Single(vm.Households).Id);
        vm.HouseholdReason = "備考の訂正";
        await vm.SaveHouseholdCommand.ExecuteAsync();
        vm.SelectDistrictFilter(vm.DistrictOptions.Single(value => value.Id == district.Id));
        await vm.GetHouseholdsCommand.ExecuteAsync();
        Assert.Equal(householdId, Assert.Single(vm.Households).Id);
        vm.HouseholdNote = "破棄する入力";
        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        Assert.True(await vm.SelectTabAsync(vm.Tabs.Single(value => value.Editor is PeopleEditor)));
        Assert.Null(vm.SelectedHousehold);
        vm.SearchText = "前の利用者の検索語";
        await vm.LockCommand.ExecuteAsync();
        fixture.Interaction.Confirm = true;
        await fixture.SignInAsync("editor");
        Assert.Null(vm.SelectedDistrictFilter); Assert.Null(vm.SelectedCategoryFilter);
        Assert.Empty(vm.SearchText);
        Assert.True(await vm.SelectTabAsync(vm.Tabs.Single(value => value.Editor is null)));
        Assert.Equal(2, vm.Households.Count);
    }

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
        fixture.Interaction.Confirm = false;
        vm.SetupPassword = vm.SetupPasswordConfirmation = Password;
        await vm.UpgradeWorkspaceCommand.ExecuteAsync();
        Assert.Empty(vm.SetupPassword); Assert.Empty(vm.SetupPasswordConfirmation);
        fixture.Interaction.Confirm = true;
        vm.SetupPassword = Password; vm.SetupPasswordConfirmation = "mismatch";
        await Assert.ThrowsAsync<UseCaseException>(() => vm.CreateWorkspaceCommand.ExecuteAsync());
        Assert.Empty(vm.SetupPassword); Assert.Empty(vm.SetupPasswordConfirmation);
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
        vm.LoginPassword = vm.SetupPassword = vm.SetupPasswordConfirmation = Password;
        var picking = vm.ChooseDirectoryCommand.ExecuteAsync();
        await fixture.Interaction.PickerStarted.Task;
        var closing = vm.DeactivateAsync();
        Assert.False(closing.IsCompleted);
        fixture.Interaction.PickerResult.SetResult("must-not-replace-the-current-directory");
        await closing;
        Assert.Empty(vm.LoginPassword); Assert.Empty(vm.SetupPassword); Assert.Empty(vm.SetupPasswordConfirmation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => picking);
        Assert.Equal(fixture.DirectoryPath, vm.WorkspaceDirectory);
    }

    [Fact]
    public async Task SkippedSignInOpensTheWorkspaceAsAdministratorRemembersItAndResumesAfterLock()
    {
        var preferences = new Preferences { SkipSignIn = true };
        await using var fixture = await UiFixture.CreateAsync(seed: true, preferences: preferences);
        var vm = fixture.ViewModel;
        Assert.False(vm.HasLastWorkspace);
        await vm.OpenWorkspaceCommand.ExecuteAsync();
        Assert.True(vm.IsSignedIn); Assert.True(vm.IsAdministrator); Assert.False(vm.IsSignInVisible);
        Assert.Equal("架空管理者", vm.SignedInUserName); Assert.Equal(UserRole.Administrator, vm.SignedInRole);
        Assert.Equal(fixture.DirectoryPath, preferences.LastWorkspaceDirectory); Assert.Equal(fixture.DirectoryPath, vm.LastWorkspaceDirectory);
        await vm.NewHouseholdCommand.ExecuteAsync();
        vm.HouseholdName = "架空自動家";
        await vm.SaveHouseholdCommand.ExecuteAsync();
        Assert.Single(vm.Households);

        await vm.LockCommand.ExecuteAsync();
        Assert.True(vm.IsSignInVisible); Assert.Empty(vm.Households); Assert.Empty(vm.SignedInUserName);
        await vm.SignInWithoutPasswordCommand.ExecuteAsync();
        Assert.True(vm.IsSignedIn); Assert.Single(vm.Households);

        vm.SkipSignIn = false;
        Assert.False(preferences.SkipSignIn);
        await vm.LockCommand.ExecuteAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.SignInWithoutPasswordCommand.ExecuteAsync());
        Assert.False(vm.IsSignedIn); Assert.Null(fixture.Session.Current);
    }

    [Fact]
    public async Task RememberedWorkspaceOpensWithoutChoosingAFolderAndStillRequiresSignInByDefault()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true);
        var preferences = new Preferences { LastWorkspaceDirectory = fixture.DirectoryPath };
        await using var vm = new WorkspaceViewModel(fixture.Application, fixture.Session, fixture.Lifecycle, new InlineDispatcher(), fixture.Interaction, preferences: preferences);
        await vm.ActivateAsync();
        Assert.True(vm.HasLastWorkspace); Assert.Empty(vm.WorkspaceDirectory); Assert.False(vm.SkipSignIn);
        await vm.OpenLastWorkspaceCommand.ExecuteAsync();
        Assert.True(vm.IsWorkspaceOpen); Assert.True(vm.IsSignInVisible); Assert.False(vm.IsSignedIn);
        Assert.Equal(fixture.DirectoryPath, vm.WorkspaceDirectory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.SignInWithoutPasswordCommand.ExecuteAsync());
        vm.SkipSignIn = true;
        Assert.False(vm.SkipSignIn); Assert.False(preferences.SkipSignIn);
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.SignInWithoutPasswordCommand.ExecuteAsync());
        Assert.False(vm.IsSignedIn);

        vm.LoginName = "admin"; vm.LoginPassword = Password;
        await vm.SignInCommand.ExecuteAsync();
        vm.SkipSignIn = true;
        Assert.True(preferences.SkipSignIn);
        await vm.LockCommand.ExecuteAsync();
        await vm.SignInWithoutPasswordCommand.ExecuteAsync();
        Assert.True(vm.IsSignedIn); Assert.True(vm.IsAdministrator);
    }

    [Fact]
    public async Task CreatedWorkspaceSignsInAutomaticallyAfterTheRecoveryCodeWhenSignInIsSkipped()
    {
        var preferences = new Preferences { SkipSignIn = true };
        await using var fixture = await UiFixture.CreateAsync(seed: false, preferences: preferences);
        var vm = fixture.ViewModel;
        vm.TempleName = "架空寺院"; vm.AdministratorLogin = "admin"; vm.AdministratorName = "架空管理者";
        vm.SetupPassword = vm.SetupPasswordConfirmation = Password; vm.IsDemo = true;
        await vm.CreateWorkspaceCommand.ExecuteAsync();
        Assert.Equal(1, fixture.Interaction.RecoveryCalls); Assert.False(vm.HasPendingRecoveryCode);
        Assert.True(vm.IsSignedIn); Assert.Equal("架空管理者", vm.SignedInUserName); Assert.Equal("admin", vm.LoginName);
        Assert.Equal(fixture.DirectoryPath, preferences.LastWorkspaceDirectory);
        Assert.Empty(vm.SetupPassword); Assert.Empty(vm.SetupPasswordConfirmation);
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

    [Fact]
    public async Task MapImageImportRetriesTheCommittedReceiptAfterTheLeaseExpiresBeforeApply()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var map = await CreateMapAsync(fixture);
        fixture.Interaction.Image = new PickedImage("地図.png", [7]);
        var lookupStart = fixture.Transactions.ReceiptLookups.Count;
        fixture.Transactions.ExpireAfterCommitOnCall = fixture.Transactions.Calls + 1;

        Assert.Equal("SESSION_EXPIRED", (await Assert.ThrowsAsync<UseCaseException>(() => map.ImportInternalBackgroundAsync())).Code);
        Assert.Null(map.InternalBackgroundAssetId); Assert.True(map.HasDraft);

        await fixture.SignInAsync("admin");
        var tab = fixture.ViewModel.Tabs.Single(value => value.Editor is MapEditor);
        Assert.True(await fixture.ViewModel.SelectTabAsync(tab));
        await map.ImportInternalBackgroundAsync();

        var importLookups = fixture.Transactions.ReceiptLookups.Skip(lookupStart).ToArray();
        // The committed result reached the editor before Apply detected expiry, so retry attaches it without another request.
        Assert.Single(importLookups);
        Assert.NotNull(map.InternalBackgroundAssetId);
        Assert.Single(fixture.Transactions.CommittedReceipts, value => value.OperationKind == "MapImage.Import.v1");
    }

    [Fact]
    public async Task MapSaveStopsEditingRetriesItsReceiptAndOnlyDiscardsAfterConfirmation()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var map = await CreateMapAsync(fixture);
        fixture.Interaction.Image = new PickedImage("保存前.png", [9]);
        await map.ImportInternalBackgroundAsync();
        Assert.NotNull(map.InternalBackgroundAssetId);
        map.InternalName = "保存前の地図"; map.Reason = "架空保存";
        var lookupStart = fixture.Transactions.ReceiptLookups.Count;
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2; // Save commits; GetMapRevision fails.

        await Assert.ThrowsAsync<IOException>(() => map.SaveCommand.ExecuteAsync());
        Assert.True(map.HasPendingSave); Assert.False(map.CanEditDraft);
        Assert.False(map.TryUpdateBackgroundTransform(false, scale: 2));
        Assert.Equal("MAP_DRAFT_READ_ONLY", (await Assert.ThrowsAsync<UseCaseException>(() => map.RemoveInternalBackgroundAsync())).Code);
        Assert.Equal("MAP_DRAFT_READ_ONLY", (await Assert.ThrowsAsync<UseCaseException>(() => map.ImportInternalBackgroundAsync())).Code);
        await map.SaveCommand.ExecuteAsync();

        var saveLookups = fixture.Transactions.ReceiptLookups.Skip(lookupStart).Take(2).ToArray();
        Assert.Equal(2, saveLookups.Length); Assert.Equal(saveLookups[0], saveLookups[1]);
        Assert.False(map.HasPendingSave); Assert.False(map.HasDraft);

        map.InternalName = "破棄する変更"; map.Reason = "架空再保存";
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2;
        await Assert.ThrowsAsync<IOException>(() => map.SaveCommand.ExecuteAsync());
        map.InternalName = "不確定保存後の変更";
        Assert.Equal("SAVE_CONFIRMATION_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => map.SaveCommand.ExecuteAsync())).Code);
        Assert.Equal("不確定保存後の変更", map.InternalName); Assert.True(map.HasPendingSave);

        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        Assert.True(await map.ReloadAfterDiscardingDraftAsync());
        Assert.False(map.HasPendingSave); Assert.False(map.IsEditing);
    }

    [Fact]
    public async Task MapVisitorApprovalAlwaysConfirmsTheSavedImageAndRejectsAChangedPlacement()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var map = await CreateMapAsync(fixture);
        fixture.Interaction.Image = new PickedImage("来訪者.png", [8]);
        await map.ImportVisitorBackgroundAsync();
        Assert.True(map.TryUpdateBackgroundTransform(true, scale: 0.0001, offsetX: 99999, offsetY: 99999));
        map.InternalName = "来訪者背景付き地図"; map.Reason = "架空保存";
        await map.SaveCommand.ExecuteAsync();
        Assert.False(map.HasDraft);

        fixture.Interaction.VisitorConfirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var approval = map.ApproveVisitorBackgroundAsync("架空承認");
        await fixture.Interaction.VisitorConfirmationStarted.Task;
        Assert.Equal(1, fixture.Interaction.VisitorConfirmationCalls);
        Assert.True(map.TryUpdateBackgroundTransform(true, offsetX: 100000));
        fixture.Interaction.VisitorConfirmation.SetResult(true);

        Assert.Equal("MAP_APPROVAL_SOURCE_CHANGED", (await Assert.ThrowsAsync<UseCaseException>(() => approval)).Code);
        Assert.DoesNotContain(fixture.Transactions.CommittedReceipts, value => value.OperationKind == "MapVisitorBackground.Approve.v1");
    }

    [Fact]
    public async Task ProtectionEditorCreatesBackupAndPortableArchivesAndDeniesNonAdministrators()
    {
        var backup = Path.Combine(Path.GetTempPath(), $"danka-{Guid.NewGuid():N}.dankabackup");
        var portable = Path.Combine(Path.GetTempPath(), $"danka-{Guid.NewGuid():N}.dankaexport");
        try
        {
            await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
            var vm = fixture.ViewModel;
            await vm.OpenWorkspaceCommand.ExecuteAsync();
            vm.LoginName = "admin"; vm.LoginPassword = "incorrect-password";
            await Assert.ThrowsAsync<UseCaseException>(() => vm.SignInCommand.ExecuteAsync());
            Assert.Empty(vm.LoginPassword);
            await fixture.SignInAsync("admin");
            var tab = vm.Tabs.Single(value => value.Editor is ProtectionEditor);
            Assert.True(await vm.SelectTabAsync(tab));
            var protection = (ProtectionEditor)tab.Editor!;

            fixture.Interaction.OutputPath = backup;
            await protection.CreateBackupCommand.ExecuteAsync();
            Assert.True(File.Exists(backup)); Assert.NotEmpty(protection.LastArchiveSummary);

            protection.PortableRecoveryCode = fixture.RecoveryCode;
            fixture.Interaction.Confirm = false;
            fixture.Interaction.OutputPath = portable;
            await protection.ExportPortableCommand.ExecuteAsync();
            Assert.False(File.Exists(portable)); Assert.Empty(protection.PortableRecoveryCode);

            protection.PortableRecoveryCode = fixture.RecoveryCode;
            fixture.Interaction.Confirm = true;
            await protection.ExportPortableCommand.ExecuteAsync();
            Assert.True(File.Exists(portable)); Assert.Empty(protection.PortableRecoveryCode);

            await vm.LockCommand.ExecuteAsync(); await fixture.SignInAsync("editor");
            Assert.True(await vm.SelectTabAsync(tab));
            Assert.False(protection.CanCreateBackup); Assert.False(protection.CanExportPortable);
            Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => protection.CreateBackupAsync())).Code);
            Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => protection.ExportPortableAsync())).Code);
        }
        finally
        {
            if (File.Exists(backup)) File.Delete(backup);
            if (File.Exists(portable)) File.Delete(portable);
        }
    }

    [Fact]
    public async Task RestoreKeepsTheCommittedRecoveryCodeUntilAcknowledgedWithoutRepeatingRestore()
    {
        var archive = Path.Combine(Path.GetTempPath(), $"danka-{Guid.NewGuid():N}.dankabackup");
        try
        {
            await using var source = await UiFixture.CreateAsync(seed: true, editors: true);
            await source.ViewModel.OpenWorkspaceCommand.ExecuteAsync(); await source.SignInAsync("admin");
            var sourceTab = source.ViewModel.Tabs.Single(value => value.Editor is ProtectionEditor);
            Assert.True(await source.ViewModel.SelectTabAsync(sourceTab));
            source.Interaction.OutputPath = archive;
            await ((ProtectionEditor)sourceTab.Editor!).CreateBackupCommand.ExecuteAsync();
            Assert.True(File.Exists(archive));

            await using var target = await UiFixture.CreateAsync(seed: false);
            var vm = target.ViewModel;
            target.Interaction.ArchivePath = archive;
            await vm.ChooseRestoreArchiveCommand.ExecuteAsync();
            Assert.Equal(archive, vm.RestoreArchivePath);
            vm.RestoreRecoveryCode = source.RecoveryCode;
            vm.RestoreAdministratorLogin = "admin";
            vm.RestoreAdministratorPassword = vm.RestoreAdministratorPasswordConfirmation = Password;
            vm.RestoreReason = "回帰テストの復旧";
            target.Interaction.FailRecovery = true;

            await Assert.ThrowsAsync<IOException>(() => vm.RestoreWorkspaceCommand.ExecuteAsync());
            Assert.True(vm.IsWorkspaceOpen); Assert.True(vm.HasPendingRecoveryCode);
            Assert.Empty(vm.RestoreRecoveryCode); Assert.Empty(vm.RestoreAdministratorPassword); Assert.Empty(vm.RestoreAdministratorPasswordConfirmation); Assert.Empty(vm.RestoreExistingAdministratorPassword);

            target.Interaction.FailRecovery = false;
            target.Interaction.AcknowledgeRecovery = false;
            vm.RestoreArchivePath = string.Empty; // Showing the pending code must not start restoration again.
            Assert.Equal("RECOVERY_CODE_PENDING", (await Assert.ThrowsAsync<UseCaseException>(() => vm.ShowRecoveryCodeCommand.ExecuteAsync())).Code);
            Assert.True(vm.IsWorkspaceOpen); Assert.True(vm.HasPendingRecoveryCode);
            target.Interaction.AcknowledgeRecovery = true;
            await vm.ShowRecoveryCodeCommand.ExecuteAsync();
            Assert.False(vm.HasPendingRecoveryCode); Assert.Equal(3, target.Interaction.RecoveryCalls);
        }
        finally { if (File.Exists(archive)) File.Delete(archive); }
    }

    [Fact, Trait("Acceptance", "T-BUR-08"), Trait("Acceptance", "T-MAP-13")]
    public async Task BurialSearchOpensChosenPublishedShapeAndCancelKeepsCurrentDraft()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var burialTab = vm.Tabs.Single(value => value.Editor is BurialEditor);
        Assert.True(await vm.SelectTabAsync(burialTab));
        var burial = (BurialEditor)burialTab.Editor!;
        await burial.NewSiteCommand.ExecuteAsync(); burial.SiteName = "公開図試験施設"; await burial.SaveSiteCommand.ExecuteAsync();
        await burial.NewSpaceCommand.ExecuteAsync(); burial.SpaceCode = "A-01"; await burial.SaveSpaceCommand.ExecuteAsync();
        var space = burial.SelectedSpace!;
        var shapes = new List<Guid>();
        for (var index = 0; index < 2; index++)
        {
            var shapeId = Guid.NewGuid(); shapes.Add(shapeId);
            var revisionId = Guid.NewGuid();
            var saved = await fixture.Application.SendAsync(new SaveMapDraft(Guid.NewGuid(), Guid.NewGuid(), 0, revisionId, 0,
                burial.SelectedSite!.Id, $"公開図{index + 1}", new MapDraftInput(100, 100,
                    [new MapShapeDraft(shapeId, new MapRectangle(10, 10, 30, 30), space.Id, null, 0)])));
            await fixture.Application.SendAsync(new PublishMap(Guid.NewGuid(), revisionId, saved.Revision, "架空の公開"));
        }
        Assert.True(await burial.SelectSpaceAsync(space));
        await burial.RefreshPublishedMapTargetsCommand.ExecuteAsync();
        Assert.Equal(2, burial.PublishedMapTargets.Count);
        var stale = burial.PublishedMapTargets.Single(value => value.ShapeId == shapes[1]);
        burial.SelectPublishedMapTarget(stale);
        burial.SpaceNote = "未保存";
        var oldDocument = (await fixture.Application.SendAsync(new GetMapDocument(stale.DocumentId)))!;
        var replacementId = Guid.NewGuid();
        var replacement = await fixture.Application.SendAsync(new SaveMapDraft(Guid.NewGuid(), stale.DocumentId, oldDocument.Revision,
            replacementId, 0, burial.SelectedSite!.Id, stale.InternalNameRaw, new MapDraftInput(100, 100, []),
            stale.PublishedRevisionId, "架空の差替え"));
        await fixture.Application.SendAsync(new PublishMap(Guid.NewGuid(), replacementId, replacement.Revision, "架空の差替え"));
        Assert.Equal("MAP_TARGET_CHANGED", (await Assert.ThrowsAsync<UseCaseException>(() => burial.OpenPublishedMapCommand.ExecuteAsync())).Code);
        Assert.Same(burialTab, vm.SelectedTab);
        Assert.Equal("未保存", burial.SpaceNote);

        await burial.RefreshPublishedMapTargetsCommand.ExecuteAsync();
        var chosen = Assert.Single(burial.PublishedMapTargets);
        burial.SelectPublishedMapTarget(chosen);
        await burial.OpenPublishedMapCommand.ExecuteAsync();
        Assert.Same(burialTab, vm.SelectedTab);
        Assert.True(burial.HasDraft);
        Assert.Equal("未保存", burial.SpaceNote);

        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        await burial.OpenPublishedMapCommand.ExecuteAsync();
        var map = (MapEditor)vm.ActiveEditor!;
        Assert.Equal(chosen.PublishedRevisionId, map.SelectedVersion!.Id);
        Assert.Equal(chosen.ShapeId, map.SelectedShape!.Value.ShapeId);
        Assert.True(map.SelectedShape.IsSelected);
        Assert.False(map.CanEditDraft);
        var shape = map.SelectedShape!;
        map.SelectShape(null);
        map.BeginDrag(shape, new MapPoint(5, 5), resize: false);
        Assert.Same(shape, map.SelectedShape);
        Assert.False(map.HasDraft);

        map.Reason = "未保存の地図入力";
        fixture.Interaction.Unsaved = UnsavedDecision.Cancel;
        await map.OpenLinkedBurialSpaceCommand.ExecuteAsync();
        Assert.Same(map, vm.ActiveEditor);
        Assert.True(map.IsActive); Assert.False(burial.IsActive);
        Assert.Equal("未保存の地図入力", map.Reason);
        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        await map.OpenLinkedBurialSpaceCommand.ExecuteAsync();
        Assert.Same(burialTab, vm.SelectedTab);
        Assert.False(map.IsActive); Assert.True(burial.IsActive);
        Assert.Equal(space.Id, burial.SelectedSpace?.Id);
    }

    [Fact, Trait("Acceptance", "T-LED-01")]
    public async Task HouseholdRelatedPersonNavigationPreservesDraftOnCancelAndOpensExactRecord()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var householdId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SaveHousehold(Guid.NewGuid(), householdId, 0, new HouseholdInput("架空世帯")));
        var personId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SavePerson(Guid.NewGuid(), personId, 0, new PersonInput("関連人物"))
        {
            Households = [new HouseholdRelationInput(Guid.NewGuid(), householdId)]
        });
        await vm.GetHouseholdsCommand.ExecuteAsync();
        Assert.True(await vm.SelectHouseholdAsync(vm.Households.Single(value => value.Id == householdId)));
        Assert.Equal(personId, Assert.Single(vm.HouseholdPeople).Id);

        vm.HouseholdNote = "未保存の備考";
        Assert.False(await vm.OpenHouseholdPersonAsync(personId));
        Assert.Null(vm.ActiveEditor); Assert.Equal("未保存の備考", vm.HouseholdNote);

        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        Assert.True(await vm.OpenHouseholdPersonAsync(personId));
        var people = Assert.IsType<PeopleEditor>(vm.ActiveEditor);
        Assert.Equal(personId, people.SelectedPerson?.Id);
    }

    [Fact, Trait("Acceptance", "T-BUR-08")]
    public async Task HouseholdRelatedBurialSpaceOpensExactCurrentRight()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var householdId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SaveHousehold(Guid.NewGuid(), householdId, 0, new HouseholdInput("墓所関連世帯")));
        var siteId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SaveBurialSite(Guid.NewGuid(), siteId, 0, new BurialSiteInput("架空墓地", BurialSiteKind.Cemetery)));
        var root = Assert.Single(await fixture.Application.SendAsync(new GetLocations(siteId)));
        var spaceId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SaveBurialSpace(Guid.NewGuid(), spaceId, 0,
            new BurialSpaceInput(siteId, root.Id, "奥-01", BurialSpaceKind.GravePlot)));
        await fixture.Application.SendAsync(new RecordBurialRight(Guid.NewGuid(), Guid.NewGuid(), new BurialRightInput(spaceId, householdId)));
        await vm.GetHouseholdsCommand.ExecuteAsync();
        Assert.True(await vm.SelectHouseholdAsync(vm.Households.Single(value => value.Id == householdId)));
        Assert.Equal(spaceId, Assert.Single(vm.HouseholdBurialSpaces).Id);
        Assert.True(await vm.OpenHouseholdBurialSpaceAsync(spaceId));
        var burial = Assert.IsType<BurialEditor>(vm.ActiveEditor);
        Assert.Equal(siteId, burial.SelectedSite?.Id);
        Assert.Equal(spaceId, burial.SelectedSpace?.Id);
        var oldSpace = burial.SelectedSpace!;
        await fixture.Application.SendAsync(new SaveBurialSpace(Guid.NewGuid(), spaceId, oldSpace.Revision,
            oldSpace.Input with { CodeRaw = "奥-02" }, "架空の番号訂正"));
        Assert.True(await vm.SelectTabAsync(vm.Tabs[0]));
        Assert.True(await vm.OpenHouseholdBurialSpaceAsync(spaceId));
        Assert.Equal("奥-02", burial.SpaceCode);
        Assert.Contains("地図", burial.PublishedMapStatusText);
    }

    [Fact, Trait("Acceptance", "T-LED-05")]
    public async Task HouseholdRelatedDeceasedOpensItsDirectHouseholdLink()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var householdId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SaveHousehold(Guid.NewGuid(), householdId, 0, new HouseholdInput("故人関連世帯")));
        var personId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SavePerson(Guid.NewGuid(), personId, 0, new PersonInput("架空故人")));
        var deceasedId = Guid.NewGuid();
        await fixture.Application.SendAsync(new SaveDeceased(Guid.NewGuid(), deceasedId, 0,
            new DeceasedInput(personId, "架空故人", new HistoricalDate { RawText = "没年不詳" }))
        {
            Households = [new HouseholdRelationInput(Guid.NewGuid(), householdId)]
        });
        await vm.GetHouseholdsCommand.ExecuteAsync();
        Assert.True(await vm.SelectHouseholdAsync(vm.Households.Single(value => value.Id == householdId)));
        Assert.Equal(deceasedId, Assert.Single(vm.HouseholdDeceased).Id);
        Assert.True(await vm.OpenHouseholdDeceasedAsync(deceasedId));
        Assert.Equal(deceasedId, Assert.IsType<DeceasedEditor>(vm.ActiveEditor).SelectedDeceased?.Id);
    }

    [Fact]
    public async Task PortableRestoreRequiresNewRecoveryCodeConfirmationBeforePublication()
    {
        var archive = Path.Combine(Path.GetTempPath(), $"danka-{Guid.NewGuid():N}.dankaexport");
        try
        {
            await using var source = await UiFixture.CreateAsync(seed: true, editors: true);
            await source.ViewModel.OpenWorkspaceCommand.ExecuteAsync(); await source.SignInAsync("admin");
            var sourceTab = source.ViewModel.Tabs.Single(value => value.Editor is ProtectionEditor);
            Assert.True(await source.ViewModel.SelectTabAsync(sourceTab));
            source.Interaction.OutputPath = archive;
            var protection = (ProtectionEditor)sourceTab.Editor!;
            protection.PortableRecoveryCode = source.RecoveryCode;
            await protection.ExportPortableCommand.ExecuteAsync();

            var dispatcher = new TrackingDispatcher();
            await using var target = await UiFixture.CreateAsync(seed: false, dispatcher: dispatcher);
            var vm = target.ViewModel;
            target.Interaction.ArchivePath = archive;
            await vm.ChooseRestoreArchiveCommand.ExecuteAsync();
            vm.RestoreRecoveryCode = source.RecoveryCode;
            vm.RestoreAdministratorLogin = "admin";
            vm.RestoreAdministratorPassword = vm.RestoreAdministratorPasswordConfirmation = Password;
            vm.RestoreReason = "可搬形式の復旧";
            await vm.RestoreWorkspaceCommand.ExecuteAsync();

            Assert.True(target.Lifecycle.IsOpen); Assert.True(vm.IsWorkspaceOpen); Assert.False(vm.HasPendingRecoveryCode);
            Assert.Equal(1, target.Interaction.RestoredRecoveryCalls); Assert.Equal(0, target.Interaction.RecoveryCalls);
            Assert.NotEqual(source.RecoveryCode, target.Interaction.LastRestoredRecoveryCode); Assert.Equal(1, dispatcher.Posts);
        }
        finally { if (File.Exists(archive)) File.Delete(archive); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PortableRestoreCodeConfirmationFailureLeavesTheTargetUnpublished(bool displayFails, bool dispatcherFails)
    {
        var archive = Path.Combine(Path.GetTempPath(), $"danka-{Guid.NewGuid():N}.dankaexport");
        try
        {
            await using var source = await UiFixture.CreateAsync(seed: true, editors: true);
            await source.ViewModel.OpenWorkspaceCommand.ExecuteAsync(); await source.SignInAsync("admin");
            var sourceTab = source.ViewModel.Tabs.Single(value => value.Editor is ProtectionEditor);
            Assert.True(await source.ViewModel.SelectTabAsync(sourceTab));
            source.Interaction.OutputPath = archive;
            var protection = (ProtectionEditor)sourceTab.Editor!;
            protection.PortableRecoveryCode = source.RecoveryCode;
            await protection.ExportPortableCommand.ExecuteAsync();

            await using var target = await UiFixture.CreateAsync(seed: false, dispatcher: dispatcherFails ? new RejectingDispatcher() : null);
            var vm = target.ViewModel;
            target.Interaction.ArchivePath = archive;
            await vm.ChooseRestoreArchiveCommand.ExecuteAsync();
            vm.RestoreRecoveryCode = source.RecoveryCode;
            vm.RestoreAdministratorLogin = "admin";
            vm.RestoreAdministratorPassword = vm.RestoreAdministratorPasswordConfirmation = Password;
            vm.RestoreReason = "可搬形式の確認失敗";
            target.Interaction.FailRestoredRecovery = displayFails;
            target.Interaction.AcknowledgeRestoredRecovery = false;

            var error = await Assert.ThrowsAnyAsync<Exception>(() => vm.RestoreWorkspaceCommand.ExecuteAsync());
            if (!displayFails && !dispatcherFails) Assert.Equal("RESTORE_RECOVERY_CODE_REQUIRED", Assert.IsType<UseCaseException>(error).Code);
            Assert.False(target.Lifecycle.IsOpen); Assert.False(vm.IsWorkspaceOpen); Assert.False(vm.HasPendingRecoveryCode);
            Assert.Empty(vm.RestoreRecoveryCode); Assert.Empty(vm.RestoreAdministratorPassword); Assert.Empty(vm.RestoreAdministratorPasswordConfirmation);
            Assert.Equal(dispatcherFails ? 0 : 1, target.Interaction.RestoredRecoveryCalls);
        }
        finally { if (File.Exists(archive)) File.Delete(archive); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortableRestoreCancellationSkipsQueuedDialogAndDrainsStartedDialog(bool startDialog)
    {
        var archive = Path.Combine(Path.GetTempPath(), $"danka-{Guid.NewGuid():N}.dankaexport");
        try
        {
            await using var source = await UiFixture.CreateAsync(seed: true, editors: true);
            await source.ViewModel.OpenWorkspaceCommand.ExecuteAsync(); await source.SignInAsync("admin");
            var sourceTab = source.ViewModel.Tabs.Single(value => value.Editor is ProtectionEditor);
            Assert.True(await source.ViewModel.SelectTabAsync(sourceTab));
            source.Interaction.OutputPath = archive;
            var protection = (ProtectionEditor)sourceTab.Editor!;
            protection.PortableRecoveryCode = source.RecoveryCode;
            await protection.ExportPortableCommand.ExecuteAsync();
            var dispatcher = new QueuedDispatcher();
            await using var target = await UiFixture.CreateAsync(seed: false, dispatcher: dispatcher);
            target.Interaction.RestoredRecoveryResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var vm = target.ViewModel;
            vm.RestoreArchivePath = archive; vm.RestoreRecoveryCode = source.RecoveryCode;
            vm.RestoreAdministratorLogin = "admin";
            vm.RestoreAdministratorPassword = vm.RestoreAdministratorPasswordConfirmation = Password;
            vm.RestoreReason = "確認画面で取消";
            var restore = vm.RestoreWorkspaceCommand.ExecuteAsync();
            await dispatcher.Posted.Task.WaitAsync(TimeSpan.FromSeconds(20));
            if (startDialog) dispatcher.Run();
            vm.RestoreWorkspaceCommand.Cancel();
            if (startDialog)
            {
                Assert.False(restore.IsCompleted);
                target.Interaction.RestoredRecoveryResult.SetCanceled();
            }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restore.WaitAsync(TimeSpan.FromSeconds(20)));
            if (!startDialog) dispatcher.Run();
            Assert.Equal(startDialog ? 1 : 0, target.Interaction.RestoredRecoveryCalls);
            Assert.False(target.Lifecycle.IsOpen);
            Assert.False(File.Exists(Path.Combine(target.DirectoryPath, "workspace.json")));
        }
        finally { if (File.Exists(archive)) File.Delete(archive); }
    }

    [Fact]
    public async Task ProtectionSettingsPreserveUncertainSaveAndDraftAcrossLockWithoutExposingItToAnotherUser()
    {
        await using var fixture = await UiFixture.CreateAsync(seed: true, editors: true);
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var tab = vm.Tabs.Single(value => value.Editor is ProtectionEditor);
        Assert.True(await vm.SelectTabAsync(tab));
        var protection = (ProtectionEditor)tab.Editor!;
        Assert.Equal(10, protection.AutomaticBackupRetainedCount);
        protection.AutomaticBackupIntervalMinutes = 5; protection.ProtectionConfigurationReason = "架空の設定変更";
        fixture.Transactions.FailOnCall = fixture.Transactions.Calls + 2;
        await Assert.ThrowsAsync<IOException>(() => protection.SaveProtectionConfigurationCommand.ExecuteAsync());
        Assert.True(protection.HasPendingProtectionConfiguration); Assert.True(protection.HasDraft);
        var operationId = fixture.Transactions.CommittedReceipts.Last().OperationId;
        fixture.Transactions.ExpireOnCall = fixture.Transactions.Calls + 1;
        await Assert.ThrowsAsync<UseCaseException>(() => protection.SaveProtectionConfigurationCommand.ExecuteAsync());
        Assert.True(protection.HasPendingProtectionConfiguration);
        await protection.SaveProtectionConfigurationCommand.ExecuteAsync();
        Assert.False(protection.HasPendingProtectionConfiguration); Assert.False(protection.HasDraft);
        Assert.Single(fixture.Transactions.CommittedReceipts, receipt => receipt.OperationId == operationId);
        Assert.Equal(5, protection.AutomaticBackupIntervalMinutes);

        protection.AutomaticBackupIntervalMinutes = 2; protection.ProtectionConfigurationReason = "未保存設定";
        await vm.LockCommand.ExecuteAsync(); Assert.True(protection.HasDraft); Assert.False(protection.IsMaintenanceAdministrator);
        await fixture.SignInAsync("admin"); Assert.True(await vm.SelectTabAsync(tab));
        Assert.Equal(2, protection.AutomaticBackupIntervalMinutes);
        fixture.Interaction.Unsaved = UnsavedDecision.Cancel;
        Assert.False(await vm.SelectTabAsync(vm.Tabs[0]));
        fixture.Interaction.Unsaved = UnsavedDecision.Discard;
        Assert.True(await vm.SelectTabAsync(vm.Tabs[0]));
        await vm.LockCommand.ExecuteAsync(); await fixture.SignInAsync("editor");
        Assert.True(await vm.SelectTabAsync(tab));
        Assert.False(protection.CanManageSettings); Assert.Empty(protection.AutomaticBackupDirectory); Assert.Empty(protection.MaintenanceRuns);
        var calls = fixture.Transactions.Calls;
        await protection.RefreshCommand.ExecuteAsync();
        Assert.Equal(calls, fixture.Transactions.Calls);
    }

    private static async Task<MapEditor> CreateMapAsync(UiFixture fixture)
    {
        var vm = fixture.ViewModel;
        await vm.OpenWorkspaceCommand.ExecuteAsync(); await fixture.SignInAsync("admin");
        var burialTab = vm.Tabs.Single(value => value.Editor is BurialEditor);
        Assert.True(await vm.SelectTabAsync(burialTab));
        var burial = (BurialEditor)burialTab.Editor!;
        await burial.NewSiteCommand.ExecuteAsync(); burial.SiteName = "回帰用施設"; await burial.SaveSiteCommand.ExecuteAsync();
        var mapTab = vm.Tabs.Single(value => value.Editor is MapEditor);
        Assert.True(await vm.SelectTabAsync(mapTab));
        var map = (MapEditor)mapTab.Editor!;
        Assert.True(await map.SelectSiteAsync(map.Sites.Single(value => value.Id == burial.SelectedSite!.Id)));
        await map.NewBlankMapCommand.ExecuteAsync();
        return map;
    }

    private sealed class Interaction : IWorkspaceInteraction, IWorkspaceFileInteraction
    {
        internal bool Confirm = true, FailRecovery, FailRestoredRecovery;
        internal bool AcknowledgeRecovery = true, AcknowledgeRestoredRecovery = true;
        internal UnsavedDecision Unsaved = UnsavedDecision.Cancel;
        internal int RecoveryCalls, RestoredRecoveryCalls;
        internal string? LastRestoredRecoveryCode;
        internal TaskCompletionSource<bool>? RestoredRecoveryResult;
        internal TaskCompletionSource<string?>? PickerResult;
        internal TaskCompletionSource PickerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal PickedImage? Image;
        internal TaskCompletionSource<bool>? VisitorConfirmation;
        internal TaskCompletionSource VisitorConfirmationStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int VisitorConfirmationCalls;
        internal string? ArchivePath;
        internal string? OutputPath;
        public ValueTask<PickedImage?> ChooseImageAsync(CancellationToken cancellationToken) => new(Image);
        public ValueTask<string?> ChooseArchiveAsync(CancellationToken cancellationToken) => new(ArchivePath);
        public ValueTask<string?> ChooseOutputPathAsync(string suggestedName, string extension, CancellationToken cancellationToken) => new(OutputPath);
        public ValueTask<bool> ConfirmGuideAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken) => new(false);
        public async ValueTask<bool> ConfirmVisitorBackgroundAsync(ReadOnlyMemory<byte> png, CancellationToken cancellationToken)
        {
            Assert.NotEqual(0, png.Length); VisitorConfirmationCalls++; VisitorConfirmationStarted.TrySetResult();
            return VisitorConfirmation is null ? false : await VisitorConfirmation.Task.WaitAsync(cancellationToken);
        }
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
        public ValueTask<bool> ConfirmRestoredRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken)
        {
            RestoredRecoveryCalls++; LastRestoredRecoveryCode = recoveryCode;
            Assert.False(string.IsNullOrEmpty(recoveryCode));
            if (FailRestoredRecovery) throw new IOException("fixture-restored-code-display-failure");
            if (RestoredRecoveryResult is not null) return new(RestoredRecoveryResult.Task);
            return new(AcknowledgeRestoredRecovery);
        }
    }

    private sealed class Preferences : IAppPreferences
    {
        public bool SkipSignIn { get; set; }
        public string? LastWorkspaceDirectory { get; set; }
    }

    private sealed class InlineDispatcher : IDispatcher { public void Post(Action action) => action(); }
    private sealed class TrackingDispatcher : IDispatcher
    {
        internal int Posts;
        public void Post(Action action) { Posts++; action(); }
    }
    private sealed class RejectingDispatcher : IDispatcher { public void Post(Action action) => throw new InvalidOperationException("fixture-dispatcher-closed"); }
    private sealed class QueuedDispatcher : IDispatcher
    {
        internal readonly TaskCompletionSource Posted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action? pending;
        public void Post(Action action) { pending = action; Posted.TrySetResult(); }
        internal void Run() { var action = pending; pending = null; action?.Invoke(); }
    }

    private sealed class FailingTransactions(LocalWorkspaceManager inner, AuthenticationSession session) : IWorkspaceTransactionFactory
    {
        internal int Calls, FailOnCall, ExpireOnCall, ExpireAfterCommitOnCall;
        internal List<Guid> ReceiptLookups { get; } = [];
        internal List<OperationReceipt> CommittedReceipts { get; } = [];

        public async ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken)
        {
            var call = ++Calls;
            if (call == FailOnCall) throw new IOException("fixture-refresh-failure");
            if (call == ExpireOnCall) throw new UseCaseException("SESSION_EXPIRED", "再ログインしてください。");
            return new TrackingTransaction(await inner.BeginAsync(cancellationToken), this, call == ExpireAfterCommitOnCall ? session : null);
        }

        private sealed class TrackingTransaction(IWorkspaceTransaction inner, FailingTransactions owner, AuthenticationSession? expireAfterCommit) : IWorkspaceTransaction
        {
            public long ContentChangeSequence => inner.ContentChangeSequence;
            public Guid DatasetId => inner.DatasetId;
            public IHouseholdRepository Households => inner.Households;
            public IPeopleRepository People => inner.People;
            public Danka.NET.Application.Memorial.IMemorialRepository Memorials => inner.Memorials;
            public Danka.NET.Application.Burial.IBurialRepository Burials => inner.Burials;
            public Danka.NET.Application.Maps.IMapRepository Maps => inner.Maps;
            public IProtectionRepository Protection => inner.Protection;
            public IAdminRepository Admin => inner.Admin;
            public Danka.NET.Application.Settings.IDirectoryRepository Directory => inner.Directory;
            public void CommitMaintenance(IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken) => inner.CommitMaintenance(audits, cancellationToken);
            public ValueTask<UserAccess?> ReadUserAccessAsync(Guid userId, CancellationToken cancellationToken) => inner.ReadUserAccessAsync(userId, cancellationToken);
            public async ValueTask<OperationReceipt?> FindReceiptAsync(Guid operationId, CancellationToken cancellationToken)
            {
                owner.ReceiptLookups.Add(operationId);
                return await inner.FindReceiptAsync(operationId, cancellationToken);
            }
            public void Commit(OperationReceipt receipt, IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken)
            {
                inner.Commit(receipt, audits, cancellationToken);
                owner.CommittedReceipts.Add(receipt);
                expireAfterCommit?.Lock();
            }
            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }

    private sealed class UiFixture(ServiceProvider services, AsyncServiceScope scope, string directory, WorkspaceViewModel vm, Interaction interaction) : IAsyncDisposable
    {
        internal string DirectoryPath => directory;
        internal WorkspaceViewModel ViewModel => vm;
        internal Interaction Interaction => interaction;
        internal IWorkspaceLifecycle Lifecycle => services.GetRequiredService<IWorkspaceLifecycle>();
        internal IAuthenticationSession Session => services.GetRequiredService<IAuthenticationSession>();
        internal IZendiator Application => scope.ServiceProvider.GetRequiredService<IZendiator>();
        internal FailingTransactions Transactions => services.GetRequiredService<FailingTransactions>();
        internal string RecoveryCode { get; private set; } = string.Empty;

        internal static async Task<UiFixture> CreateAsync(bool seed, bool editors = false, IDispatcher? dispatcher = null, IAppPreferences? preferences = null)
        {
            var recoveryCode = string.Empty;
            var directory = Path.Combine(Path.GetTempPath(), "Danka.NET.UiFixtures", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var registrations = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace();
            registrations.AddSingleton<IMapImageCodec, FixtureMapImageCodec>();
            registrations.AddSingleton<FailingTransactions>();
            registrations.AddSingleton<IWorkspaceTransactionFactory>(provider => provider.GetRequiredService<FailingTransactions>());
            var interaction = new Interaction();
            registrations.AddSingleton<IWorkspaceInteraction>(interaction);
            registrations.AddSingleton<IWorkspaceFileInteraction>(interaction);
            registrations.AddSingleton<IDispatcher>(dispatcher ?? new InlineDispatcher());
            if (editors)
            {
                registrations.AddScoped<WorkspaceEditor, PeopleEditor>();
                registrations.AddScoped<WorkspaceEditor, MemorialEditor>();
                registrations.AddScoped<WorkspaceEditor, BurialEditor>();
                registrations.AddScoped<WorkspaceEditor, DeceasedEditor>();
                registrations.AddScoped<WorkspaceEditor, MapEditor>();
                registrations.AddScoped<WorkspaceEditor, ProtectionEditor>();
                registrations.AddScoped<WorkspaceEditor, DirectorySettingsEditor>();
                registrations.AddScoped<WorkspaceEditor, AdminEditor>();
            }
            var services = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
            if (seed)
            {
                var created = await services.GetRequiredService<WorkspaceBootstrap>().CreateAsync(directory, new("架空寺院", true, "admin", "架空管理者", Password));
                recoveryCode = created.RecoveryCode;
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
                services.GetRequiredService<IWorkspaceLifecycle>(), services.GetRequiredService<IDispatcher>(), interaction, scope.ServiceProvider.GetServices<WorkspaceEditor>(), preferences) { WorkspaceDirectory = directory };
            await vm.ActivateAsync();
            return new(services, scope, directory, vm, interaction) { RecoveryCode = recoveryCode };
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

    private sealed class FixtureMapImageCodec : IMapImageCodec
    {
        private static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0, 0, 0, 0, 0];
        public ValueTask<DecodedMapImage> DecodeAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) => new(new DecodedMapImage("image/png", 1, 1, 1, 1, Png.ToArray()));
    }
}

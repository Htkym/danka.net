using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Presentation.Security;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class AdminEditorView : UserControl
{
    public AdminEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is AdminEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public AdminEditor ViewModel => (AdminEditor)DataContext;
    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility AdminVisibility(bool administrator) => administrator ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility NonAdminVisibility(bool administrator) => administrator ? Visibility.Collapsed : Visibility.Visible;
    public static int RoleIndex(UserRole role) => role switch { UserRole.Administrator => 0, UserRole.Editor => 1, _ => 2 };
    public static bool IsActive(UserStatus status) => status == UserStatus.Active;
    public static string UserDescription(string login, UserRole role, UserStatus status) =>
        $"{login} / {RoleText(role)} / {(status == UserStatus.Active ? "有効" : "停止")}";
    public static string AuditHeading(DateTimeOffset time, string action) => $"{time.LocalDateTime:yyyy/MM/dd HH:mm:ss} / {action}";
    public static string AuditActor(ActorKind kind, Guid? userId) => $"操作: {DisplayText.Of(kind)} / 利用者: {userId?.ToString() ?? "-"}";
    public static string AuditTarget(string entityType, Guid entityId) => $"対象: {entityType} / {entityId}";
    public static string AuditReason(string? reason) => $"理由: {reason ?? "-"}";

    private static string RoleText(UserRole role) => role switch
    {
        UserRole.Administrator => "管理者",
        UserRole.Editor => "入力担当",
        _ => "閲覧者"
    };

    private void OnInputChanged(object sender, TextChangedEventArgs e) => (DataContext as AdminEditor)?.RecordActivity();
    private void OnPasswordChanged(object sender, RoutedEventArgs e) => (DataContext as AdminEditor)?.RecordActivity();
    private void OnRoleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not AdminEditor editor || sender is not ComboBox combo || !editor.IsEditingUser) return;
        editor.RecordActivity();
        editor.Role = combo.SelectedIndex switch { 0 => UserRole.Administrator, 1 => UserRole.Editor, _ => UserRole.Viewer };
    }
    private void OnStatusToggled(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdminEditor editor || sender is not ToggleSwitch toggle || !editor.IsEditingUser) return;
        editor.RecordActivity();
        editor.Status = toggle.IsOn ? UserStatus.Active : UserStatus.Disabled;
    }

    private async void OnUserSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not AdminEditor editor || editor.IsApplyingUserSelection || sender is not ListView list) return;
        try { if (await editor.SelectUserAsync(list.SelectedItem as AppUserDetails)) return; }
        catch { }
        list.SelectedItem = editor.SelectedUser;
    }
}

using Danka.Application;
using Danka.Application.Generated;
using Zen.Mvvm;

namespace Danka.Presentation;

[ViewModel]
public sealed partial class ShellViewModel
{
    private readonly IZendiator _application;

    public ShellViewModel(IZendiator application)
    {
        _application = application;
        StatusText = "利用準備の状態を確認します。";
        ErrorText = string.Empty;
    }

    [Observable]
    public partial string StatusText { get; private set; }

    [Observable]
    public partial string ErrorText { get; private set; }

    [Observable]
    public partial bool CanUseBusinessFeatures { get; private set; }

    [Command]
    private async ValueTask RefreshAsync(CancellationToken cancellationToken)
    {
        ErrorText = string.Empty;
        CanUseBusinessFeatures = false;
        try
        {
            var status = await _application.SendAsync(new GetWorkspaceStatus(), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            StatusText = status.Description;
            CanUseBusinessFeatures = status.CanUseBusinessFeatures;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StatusText = "確認を取り消しました。";
            throw;
        }
        catch
        {
            ErrorText = "利用準備の確認に失敗しました。再確認してください。";
            throw;
        }
    }
}

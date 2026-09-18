using Danka.NET.Application;
using Danka.NET.Application.Generated;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

[ViewModel]
public sealed partial class ShellViewModel : Screen
{
    private readonly IZendiator _application;
    private ActivationScope? _activation;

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

    public bool CanRefresh => _activation is not null && !_activation.Token.IsCancellationRequested;

    protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        _activation = scope;
        scope.Add(Disposable.Create(RefreshCommand.Cancel));
        RefreshCommand.NotifyCanExecuteChanged();
        return ValueTask.CompletedTask;
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        _activation = null;
        RefreshCommand.NotifyCanExecuteChanged();
        return ValueTask.CompletedTask;
    }

    [Command(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var activation = _activation ?? throw new InvalidOperationException("The screen is inactive.");
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        await activation.Run(async lifetimeToken =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, cancellationToken);
            try { await RefreshCoreAsync(linked.Token); }
            catch (Exception error) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error); }
        });
        // The screen handled this operation's error. The command still returns it to its caller.
        failure?.Throw();
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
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

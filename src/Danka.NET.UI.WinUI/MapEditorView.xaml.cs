using Danka.NET.Application.Burial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Danka.NET.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;

namespace Danka.NET.UI.WinUI;

public sealed partial class MapEditorView : UserControl
{
    private Windows.Foundation.Point? panPoint;

    public MapEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is MapEditor) Bindings.Update(); else Bindings.StopTracking(); SetEditor(args.NewValue as MapEditor); };
        Loaded += (_, _) => RequestBackgrounds();
        Unloaded += (_, _) => ClearBackgrounds();
    }

    public MapEditor ViewModel => (MapEditor)DataContext;
    public Array VerificationResults { get; } = new[] { VerificationStatus.Confirmed, VerificationStatus.NeedsReview };
    public static bool IsAvailable(bool busy) => !busy;
    public static string VersionText(int version, MapRevisionStatus status) => $"第{version}版 / {status switch { MapRevisionStatus.Draft => "下書き", MapRevisionStatus.Published => "公開済み", MapRevisionStatus.Superseded => "過去版", _ => "不明" }}";
    public static string VersionCountText(int count) => $"{count} 版";
    public static string BoundsText(double x, double y, double width, double height) => $"X {x:0.##}, Y {y:0.##}, 幅 {width:0.##}, 高さ {height:0.##}";
    public static string DiagnosticText(string code, string message) => $"{DiagnosticStatus(code)}: {message}";
    public static double SelectedValue(MapShapeEditor? shape, int part) => shape is null ? double.NaN : part switch { 0 => shape.X, 1 => shape.Y, 2 => shape.Width, _ => shape.Height };
    public static Visibility HighlightVisibility(bool selected) => selected ? Visibility.Visible : Visibility.Collapsed;

    private async void OnSiteSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox box) return;
        try { if (await ViewModel.SelectSiteAsync(box.SelectedItem as Danka.NET.Application.Burial.BurialSiteDetails)) return; }
        catch { }
        box.SelectedItem = ViewModel.SelectedSite;
    }

    private async void OnDocumentSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView list) return;
        try { if (await ViewModel.SelectDocumentAsync(list.SelectedItem as Danka.NET.Application.Maps.MapDocumentDetails)) return; }
        catch { }
        list.SelectedItem = ViewModel.SelectedDocument;
    }

    private async void OnVersionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView list) return;
        try { if (await ViewModel.SelectVersionAsync(list.SelectedItem as Danka.NET.Application.Maps.MapRevisionSummary)) return; }
        catch { }
        list.SelectedItem = ViewModel.SelectedVersion;
    }

    private void OnShapeSelectionChanged(object sender, SelectionChangedEventArgs e) => ViewModel.SelectShape((sender as ListView)?.SelectedItem as MapShapeEditor);
    private void OnBurialSpaceSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchBurialSpacesCommand);
    private void OnInputChanged(object sender, TextChangedEventArgs e) => (DataContext as MapEditor)?.RecordActivity();
    private void OnCanvasWidthChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) { if (!ViewModel.TryUpdateCanvasSize(width: args.NewValue)) sender.Value = ViewModel.CanvasWidth; }
    private void OnCanvasHeightChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) { if (!ViewModel.TryUpdateCanvasSize(height: args.NewValue)) sender.Value = ViewModel.CanvasHeight; }
    private void OnXChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) { if (!ViewModel.TryUpdateSelectedBounds(x: args.NewValue)) sender.Value = SelectedValue(ViewModel.SelectedShape, 0); }
    private void OnYChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) { if (!ViewModel.TryUpdateSelectedBounds(y: args.NewValue)) sender.Value = SelectedValue(ViewModel.SelectedShape, 1); }
    private void OnWidthChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) { if (!ViewModel.TryUpdateSelectedBounds(width: args.NewValue)) sender.Value = SelectedValue(ViewModel.SelectedShape, 2); }
    private void OnHeightChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) { if (!ViewModel.TryUpdateSelectedBounds(height: args.NewValue)) sender.Value = SelectedValue(ViewModel.SelectedShape, 3); }
    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e) => ViewModel.FitToViewport(e.NewSize.Width, e.NewSize.Height);
    private void OnFit(object sender, RoutedEventArgs e) => ViewModel.FitToViewport(MapViewportHost.ActualWidth, MapViewportHost.ActualHeight);

    private void OnShapePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: MapShapeEditor shape }) return;
        ViewModel.BeginDrag(shape, Point(e), e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control));
        if (ViewModel.CanEditDraft && sender is UIElement element) element.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnShapePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        ViewModel.UpdateDrag(Point(e)); e.Handled = true;
    }

    private void OnShapePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        ViewModel.EndDrag(); if (sender is UIElement element) element.ReleasePointerCapture(e.Pointer); e.Handled = true;
    }

    private void OnViewportPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(MapViewportHost);
        if (!point.Properties.IsMiddleButtonPressed) return;
        panPoint = point.Position; MapViewportHost.CapturePointer(e.Pointer); MapViewportHost.Focus(FocusState.Pointer);
    }

    private void OnViewportPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (panPoint is not { } previous) return;
        var current = e.GetCurrentPoint(MapViewportHost).Position; ViewModel.PanBy(current.X - previous.X, current.Y - previous.Y); panPoint = current;
    }

    private void OnViewportPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        panPoint = null; MapViewportHost.ReleasePointerCapture(e.Pointer);
    }

    private void OnViewportPointerWheelChanged(object sender, PointerRoutedEventArgs e) => ViewModel.ZoomBy(e.GetCurrentPoint(MapViewportHost).Properties.MouseWheelDelta > 0 ? 1.1 : 0.9, Point(e));
    private void OnViewportKeyDown(object sender, KeyRoutedEventArgs e)
    {
        const double step = 5;
        if (e.Key == VirtualKey.F) { ViewModel.FitToViewport(MapViewportHost.ActualWidth, MapViewportHost.ActualHeight); e.Handled = true; return; }
        var resize = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Left: if (resize) ViewModel.TryUpdateSelectedBounds(width: Math.Max(1, SelectedValue(ViewModel.SelectedShape, 2) - step)); else ViewModel.TryUpdateSelectedBounds(x: SelectedValue(ViewModel.SelectedShape, 0) - step); break;
            case VirtualKey.Right: if (resize) ViewModel.TryUpdateSelectedBounds(width: SelectedValue(ViewModel.SelectedShape, 2) + step); else ViewModel.TryUpdateSelectedBounds(x: SelectedValue(ViewModel.SelectedShape, 0) + step); break;
            case VirtualKey.Up: if (resize) ViewModel.TryUpdateSelectedBounds(height: Math.Max(1, SelectedValue(ViewModel.SelectedShape, 3) - step)); else ViewModel.TryUpdateSelectedBounds(y: SelectedValue(ViewModel.SelectedShape, 1) - step); break;
            case VirtualKey.Down: if (resize) ViewModel.TryUpdateSelectedBounds(height: SelectedValue(ViewModel.SelectedShape, 3) + step); else ViewModel.TryUpdateSelectedBounds(y: SelectedValue(ViewModel.SelectedShape, 1) + step); break;
            default: return;
        }
        e.Handled = true;
    }

    private async void OnPublishAsync(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "地図を公開しますか", Content = "公開すると、この下書きは公開版になります。診断結果と公開理由を確認してください。", PrimaryButtonText = "公開", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try { await ViewModel.PublishMapAsync(); } catch { }
    }

    private MapPoint Point(PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(MapViewportHost);
        return new(point.Position.X, point.Position.Y);
    }

    private void OnBurialSpaceLabelLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock { Tag: BurialSpaceDetails space } text) text.Text = ViewModel.BurialSpaceLabel(space);
    }
    private static string DiagnosticStatus(string code) => code switch
    {
        "NeedsReview" => "要確認",
        "UnlinkedShape" => "未紐付け",
        "SpaceWithoutShape" => "図形なし",
        "SpaceLocationUnconfirmed" => "所在未確認",
        _ => "確認が必要"
    };
}

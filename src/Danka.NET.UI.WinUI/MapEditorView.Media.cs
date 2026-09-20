using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

public sealed partial class MapEditorView
{
    private MapEditor? editor;
    private long internalTicket;
    private long visitorTicket;
    private Guid? internalAssetId;
    private Guid? visitorAssetId;
    private int internalWidth;
    private int internalHeight;
    private int visitorWidth;
    private int visitorHeight;
    private Guid? internalLoadingAssetId;
    private Guid? visitorLoadingAssetId;
    private Guid? internalFailedAssetId;
    private Guid? visitorFailedAssetId;

    private void SetEditor(MapEditor? value)
    {
        if (ReferenceEquals(editor, value)) return;
        if (editor is not null) editor.PropertyChanged -= OnEditorPropertyChanged;
        ClearBackgrounds();
        editor = value;
        if (editor is not null) editor.PropertyChanged += OnEditorPropertyChanged;
        RequestBackgrounds();
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, editor)) return;
        if (args.PropertyName is nameof(MapEditor.InternalBackgroundAssetId) or nameof(MapEditor.VisitorBackgroundAssetId))
        {
            ResetMissingOrChangedLayers();
            RequestBackgrounds();
        }
        else if (args.PropertyName is nameof(MapEditor.InternalBackgroundScale) or nameof(MapEditor.InternalBackgroundOffsetX) or nameof(MapEditor.InternalBackgroundOffsetY)
            or nameof(MapEditor.VisitorBackgroundScale) or nameof(MapEditor.VisitorBackgroundOffsetX) or nameof(MapEditor.VisitorBackgroundOffsetY)
            ) UpdateBackgroundLayout();
        else if (args.PropertyName == nameof(MapEditor.BackgroundDisplayIndex))
        {
            UpdateBackgroundLayout();
            MarkVisitorBackgroundViewedIfVisible();
        }
        else if (args.PropertyName == nameof(MapEditor.CanShowBackgrounds))
        {
            if (editor is { CanShowBackgrounds: false }) ClearBackgrounds();
            else RequestBackgrounds();
        }
    }

    private void RequestBackgrounds()
    {
        if (!IsLoaded || editor is not { CanShowBackgrounds: true } value) return;
        ResetMissingOrChangedLayers();
        if (value.InternalBackgroundAssetId is { } internalId && InternalBackgroundImage.Source is null && internalLoadingAssetId != internalId && internalFailedAssetId != internalId)
        {
            internalLoadingAssetId = internalId;
            _ = LoadLayerAsync(value, internalId, false, ++internalTicket);
        }
        if (value.VisitorBackgroundAssetId is { } visitorId && VisitorBackgroundImage.Source is null && visitorLoadingAssetId != visitorId && visitorFailedAssetId != visitorId)
        {
            visitorLoadingAssetId = visitorId;
            _ = LoadLayerAsync(value, visitorId, true, ++visitorTicket);
        }
        UpdateBackgroundLayout();
    }

    private async Task LoadLayerAsync(MapEditor owner, Guid assetId, bool visitor, long ticket)
    {
        var failed = false;
        try
        {
            await owner.LoadBackgroundAsync(assetId, (image, token) => RenderLayerAsync(owner, image, visitor, ticket, token));
        }
        catch (OperationCanceledException) { failed = true; }
        catch { failed = true; }
        finally
        {
            if (IsCurrent(owner, assetId, visitor, ticket))
            {
                if (visitor)
                {
                    visitorLoadingAssetId = null;
                    if (failed) visitorFailedAssetId = assetId;
                }
                else
                {
                    internalLoadingAssetId = null;
                    if (failed) internalFailedAssetId = assetId;
                }
            }
        }
    }

    private async Task RenderLayerAsync(MapEditor owner, MapImageData image, bool visitor, long ticket, CancellationToken token)
    {
        if (!IsCurrent(owner, image.AssetId, visitor, ticket)) return;
        var bytes = image.PngBytes.ToArray();
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer()).AsTask(token);
            stream.Seek(0);
            var source = new BitmapImage();
            await source.SetSourceAsync(stream).AsTask(token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent(owner, image.AssetId, visitor, ticket)) return;
            if (visitor)
            {
                VisitorBackgroundImage.Source = source; visitorWidth = image.Width; visitorHeight = image.Height;
            }
            else { InternalBackgroundImage.Source = source; internalWidth = image.Width; internalHeight = image.Height; }
            UpdateBackgroundLayout();
            MarkVisitorBackgroundViewedIfVisible();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private bool IsCurrent(MapEditor owner, Guid assetId, bool visitor, long ticket) => IsLoaded && owner.CanShowBackgrounds && ReferenceEquals(editor, owner)
        && (visitor ? visitorTicket == ticket && owner.VisitorBackgroundAssetId == assetId : internalTicket == ticket && owner.InternalBackgroundAssetId == assetId);

    private void ResetMissingOrChangedLayers()
    {
        if (editor?.InternalBackgroundAssetId == internalAssetId) { }
        else { internalAssetId = editor?.InternalBackgroundAssetId; internalWidth = internalHeight = 0; internalLoadingAssetId = internalFailedAssetId = null; InternalBackgroundImage.Source = null; internalTicket++; }
        if (editor?.VisitorBackgroundAssetId == visitorAssetId) { }
        else { visitorAssetId = editor?.VisitorBackgroundAssetId; visitorWidth = visitorHeight = 0; visitorLoadingAssetId = visitorFailedAssetId = null; VisitorBackgroundImage.Source = null; visitorTicket++; }
    }

    private void ClearBackgrounds()
    {
        internalTicket++; visitorTicket++; internalAssetId = visitorAssetId = internalLoadingAssetId = visitorLoadingAssetId = internalFailedAssetId = visitorFailedAssetId = null; internalWidth = internalHeight = visitorWidth = visitorHeight = 0;
        if (InternalBackgroundImage is not null) InternalBackgroundImage.Source = null;
        if (VisitorBackgroundImage is not null) VisitorBackgroundImage.Source = null;
    }

    private void UpdateBackgroundLayout()
    {
        if (editor is null) return;
        UpdateLayer(InternalBackgroundImage, internalWidth, internalHeight, editor.InternalBackgroundScale, editor.InternalBackgroundOffsetX, editor.InternalBackgroundOffsetY, editor.BackgroundDisplayIndex == 0);
        UpdateLayer(VisitorBackgroundImage, visitorWidth, visitorHeight, editor.VisitorBackgroundScale, editor.VisitorBackgroundOffsetX, editor.VisitorBackgroundOffsetY, editor.BackgroundDisplayIndex == 1);
    }

    private static void UpdateLayer(Image image, int width, int height, double scale, double offsetX, double offsetY, bool visible)
    {
        image.Visibility = visible && image.Source is not null ? Visibility.Visible : Visibility.Collapsed;
        if (width <= 0 || height <= 0) return;
        image.Width = width * scale; image.Height = height * scale; Canvas.SetLeft(image, offsetX); Canvas.SetTop(image, offsetY);
    }

    private void MarkVisitorBackgroundViewedIfVisible()
    {
        if (editor is { CanShowBackgrounds: true, BackgroundDisplayIndex: 1, VisitorBackgroundAssetId: { } assetId } && VisitorBackgroundImage.Source is not null)
            editor.MarkVisitorBackgroundViewed(assetId);
    }

    private async void OnImportInternalBackgroundAsync(object sender, RoutedEventArgs e) { try { await ViewModel.ImportInternalBackgroundAsync(); } catch { } }
    private async void OnImportVisitorBackgroundAsync(object sender, RoutedEventArgs e) { try { await ViewModel.ImportVisitorBackgroundAsync(); } catch { } }
    private async void OnRemoveInternalBackgroundAsync(object sender, RoutedEventArgs e) { try { await ViewModel.RemoveInternalBackgroundAsync(); } catch { } }
    private async void OnRemoveVisitorBackgroundAsync(object sender, RoutedEventArgs e) { try { await ViewModel.RemoveVisitorBackgroundAsync(); } catch { } }

    private async void OnApproveVisitorBackgroundAsync(object sender, RoutedEventArgs e) { try { await ViewModel.ApproveVisitorBackgroundAsync(ViewModel.VisitorApprovalReason); } catch { } }

    private async void OnExportVisitorGuideAsync(object sender, RoutedEventArgs e) { try { await ViewModel.ExportVisitorGuideAsync(); } catch { } }

    private void OnInternalScaleChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetBackgroundValue(sender, ViewModel.TryUpdateBackgroundTransform(false, scale: args.NewValue), ViewModel.InternalBackgroundScale);
    private void OnInternalOffsetXChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetBackgroundValue(sender, ViewModel.TryUpdateBackgroundTransform(false, offsetX: args.NewValue), ViewModel.InternalBackgroundOffsetX);
    private void OnInternalOffsetYChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetBackgroundValue(sender, ViewModel.TryUpdateBackgroundTransform(false, offsetY: args.NewValue), ViewModel.InternalBackgroundOffsetY);
    private void OnVisitorScaleChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetBackgroundValue(sender, ViewModel.TryUpdateBackgroundTransform(true, scale: args.NewValue), ViewModel.VisitorBackgroundScale);
    private void OnVisitorOffsetXChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetBackgroundValue(sender, ViewModel.TryUpdateBackgroundTransform(true, offsetX: args.NewValue), ViewModel.VisitorBackgroundOffsetX);
    private void OnVisitorOffsetYChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetBackgroundValue(sender, ViewModel.TryUpdateBackgroundTransform(true, offsetY: args.NewValue), ViewModel.VisitorBackgroundOffsetY);
    private static void ResetBackgroundValue(NumberBox sender, bool accepted, double value) { if (!accepted) sender.Value = value; }

    private void OnEntranceXChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetGuideValue(sender, ViewModel.TryUpdateGuidePoint(0, x: args.NewValue), ViewModel.EntranceX);
    private void OnEntranceYChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetGuideValue(sender, ViewModel.TryUpdateGuidePoint(0, y: args.NewValue), ViewModel.EntranceY);
    private void OnArrowStartXChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetGuideValue(sender, ViewModel.TryUpdateGuidePoint(1, x: args.NewValue), ViewModel.ArrowStartX);
    private void OnArrowStartYChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetGuideValue(sender, ViewModel.TryUpdateGuidePoint(1, y: args.NewValue), ViewModel.ArrowStartY);
    private void OnArrowEndXChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetGuideValue(sender, ViewModel.TryUpdateGuidePoint(2, x: args.NewValue), ViewModel.ArrowEndX);
    private void OnArrowEndYChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => ResetGuideValue(sender, ViewModel.TryUpdateGuidePoint(2, y: args.NewValue), ViewModel.ArrowEndY);
    private static void ResetGuideValue(NumberBox sender, bool accepted, double value) { if (!accepted) sender.Value = value; }
}

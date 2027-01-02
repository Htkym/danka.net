using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspaceFileInteraction
{
    private async Task<PickedImage?> PickMapPageAsync(FileStream file, string name, CancellationToken token)
    {
        using var stream = file.AsRandomAccessStream();
        var pdf = await MapPdfPage.OpenAsync(stream, token);
        uint current = 1;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var preview = await MapPdfPage.RenderAsync(pdf, current, true, token);
            var bitmap = new BitmapImage();
            try
            {
                using var memory = new MemoryStream(preview, writable: false);
                using var input = memory.AsRandomAccessStream();
                await bitmap.SetSourceAsync(input).AsTask(token);
            }
            finally { CryptographicOperations.ZeroMemory(preview); }
            var dialog = interaction.Dialog("下敷きに使うページを選択", "");
            var page = new TextBox { Text = current.ToString(), Header = $"ページ（全{pdf.PageCount}ページ）", IsEnabled = pdf.PageCount > 1 };
            page.GotFocus += static (_, _) => JapaneseInput.SetOpen(false);
            AutomationProperties.SetAutomationId(page, "MapPdfPageNumber");
            var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, MaxWidth = 490,
                MaxHeight = Math.Clamp(dialog.XamlRoot.Size.Height - 360, 120, 360) };
            AutomationProperties.SetName(image, $"PDFの{current}ページ目");
            dialog.Content = new StackPanel { Spacing = 12, Children =
            {
                page, image, new TextBlock { Text = "表示したページだけをこの端末でPNGに変換します。", TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap }
            }};
            dialog.PrimaryButtonText = "このページを取り込む";
            if (pdf.PageCount > 1) dialog.SecondaryButtonText = "ページを表示";
            dialog.CloseButtonText = "キャンセル";
            dialog.IsSecondaryButtonEnabled = false;
            var next = current;
            page.TextChanging += (_, _) =>
            {
                var valid = uint.TryParse(page.Text.Normalize(NormalizationForm.FormKC), out next) && next > 0 && next <= pdf.PageCount;
                dialog.IsPrimaryButtonEnabled = valid && next == current;
                dialog.IsSecondaryButtonEnabled = valid && next != current;
                image.Opacity = dialog.IsPrimaryButtonEnabled ? 1 : 0.25;
            };
            var choice = await WorkspaceInteraction.ShowAsync(dialog, result => result, token);
            if (choice == ContentDialogResult.None) return null;
            if (choice == ContentDialogResult.Primary)
                return new($"{name}-p{current}.png", await MapPdfPage.RenderAsync(pdf, current, false, token));
            current = next;
        }
    }
}

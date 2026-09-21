namespace Danka.NET.Presentation;

public interface IWorkspaceFileInteraction
{
    ValueTask<PickedImage?> ChooseImageAsync(CancellationToken cancellationToken);
    ValueTask<string?> ChooseOutputPathAsync(string suggestedName, string extension, CancellationToken cancellationToken);
    ValueTask<bool> ConfirmGuideAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken);
    ValueTask<bool> ConfirmVisitorBackgroundAsync(ReadOnlyMemory<byte> png, CancellationToken cancellationToken);
}

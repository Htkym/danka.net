namespace Danka.NET.Application.Assets;

public sealed record ImageImportResult(Guid OriginalAssetId, Guid ImageAssetId, int Width, int Height, long ContentSequence);

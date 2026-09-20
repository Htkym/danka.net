using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Assets;

public sealed record ImportMapImage(Guid OperationId, string OriginalFileNameRaw, AssetKind Kind, ReadOnlyMemory<byte> Bytes) : ICommand<ImageImportResult>
{
    public override string ToString() => nameof(ImportMapImage);
}

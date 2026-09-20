using System.Security.Cryptography;
namespace Danka.NET.Application.Maps;
public sealed class VisitorGuidePreview(byte[] bytes) : IDisposable
{
    public ReadOnlyMemory<byte> PdfBytes => bytes;
    public void Dispose() => CryptographicOperations.ZeroMemory(bytes);
}

using System.Security.Cryptography;

namespace Danka.NET.Presentation;

public sealed class PickedImage(string name, byte[] bytes) : IDisposable
{
    public string Name { get; } = name;
    public ReadOnlyMemory<byte> Bytes => bytes;
    public void Dispose() => CryptographicOperations.ZeroMemory(bytes);
}

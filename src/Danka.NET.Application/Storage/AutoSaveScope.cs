namespace Danka.NET.Application.Storage;

public sealed class AutoSaveScope : IDisposable
{
    private static readonly AsyncLocal<bool> Active = new();
    private readonly bool previous = Active.Value;

    private AutoSaveScope() => Active.Value = true;

    public static AutoSaveScope Enter() => new();
    public static bool IsActive => Active.Value;
    public void Dispose() => Active.Value = previous;
}

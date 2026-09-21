using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Danka.NET.Infrastructure.Storage;

public sealed class OutputFileStore : IOutputFileStore
{
    public ValueTask<IStagedOutputFile> StageAsync(string destination, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) =>
        StageStreamAsync(destination, (stream, token) => stream.WriteAsync(bytes, token).AsTask(), cancellationToken);

    internal async ValueTask<IStagedOutputFile> StageStreamAsync(string destination, Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(destination) || !Path.IsPathFullyQualified(destination)) throw Invalid();
        string target;
        try { target = Path.GetFullPath(destination); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { throw Invalid(); }
        var directory = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(Path.GetFileName(target)) || Path.GetFileName(target).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw Invalid();
        EnsureDirectory(directory);
        if (Path.Exists(target)) throw Exists();
        var temporary = Path.Combine(directory, ".danka-output-" + Guid.NewGuid().ToString("N") + ".tmp");
        var stream = CreateTemporary(temporary);
        try
        {
            await write(stream, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            stream.Flush(flushToDisk: true);
            cancellationToken.ThrowIfCancellationRequested();
            return new StagedOutput(target, temporary, directory, stream);
        }
        catch
        {
            try { DeleteOwned(stream.SafeFileHandle); }
            finally { await stream.DisposeAsync().ConfigureAwait(false); }
            throw;
        }
    }

    private static void EnsureDirectory(string directory)
    {
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0) throw Invalid();
    }
    private static UseCaseException Invalid() => new("OUTPUT_PATH_INVALID", "出力先のフォルダーを確認してください。");
    private static UseCaseException Exists() => new("OUTPUT_EXISTS", "同じ名前のファイルがあります。別の名前を選んでください。");

    internal static FileStream OpenForVerifiedDeletion(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Danka.NET output staging requires Windows.");
        var handle = CreateFileW(ToNativePath(path), 0x80010000, FileShare.Read, IntPtr.Zero, 3, 0x4A200080, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error(); handle.Dispose();
            throw OpenRetentionFailure(error);
        }
        try
        {
            if (!GetFileInformationByHandle(handle, out var information) ||
                (information.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("Invalid backup file.");
            return new FileStream(handle, FileAccess.Read, 65536, isAsync: true);
        }
        catch { handle.Dispose(); throw; }
    }

    private static FileStream CreateTemporary(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Danka.NET output staging requires Windows.");
        // Keep DELETE access until completion. Every later reader must share deletion, so it cannot strand a rejected output.
        // FILE_FLAG_DELETE_ON_CLOSE is deliberately absent: it cannot be cleared for a successful promotion.
        var handle = CreateFileW(ToNativePath(path), 0xC0010000, FileShare.Read | FileShare.Delete, IntPtr.Zero, 1, 0xC0000080, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error(); handle.Dispose();
            throw new IOException("The output temporary file could not be created.", new Win32Exception(error));
        }
        try { return new FileStream(handle, FileAccess.ReadWrite, 4096, isAsync: true); }
        catch { try { DeleteOwned(handle); } finally { handle.Dispose(); } throw; }
    }

    internal static void DeleteOwned(SafeFileHandle handle)
    {
        byte delete = 1; // FILE_DISPOSITION_INFO contains a one-byte BOOLEAN.
        if (!SetFileInformationByHandle(handle, 4, ref delete, 1))
            throw new IOException("The output temporary file could not be removed.", new Win32Exception(Marshal.GetLastWin32Error()));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, FileShare shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, ref byte information, uint size);

    private static string ToNativePath(string path) => path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path :
        path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

    private static Exception OpenRetentionFailure(int error) => error switch
    {
        2 => new FileNotFoundException("The backup file was not found."),
        3 => new DirectoryNotFoundException("The backup directory was not found."),
        _ => new IOException("The backup file could not be opened for retention.", new Win32Exception(error))
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private sealed class StagedOutput(string target, string temporary, string directory, FileStream stream) : IStagedOutputFile
    {
        private bool finished;
        public void Complete() => Complete(static () => { });
        public void Complete(Action persist)
        {
            ArgumentNullException.ThrowIfNull(persist);
            ObjectDisposedException.ThrowIf(finished, this);
            EnsureDirectory(directory);
            if (Path.Exists(target)) throw Exists();
            if ((File.GetAttributes(temporary) & FileAttributes.ReparsePoint) != 0) throw Invalid();
            File.Move(temporary, target, overwrite: false);
            persist();
            finished = true;
        }
        public async ValueTask DisposeAsync()
        {
            if (stream.SafeFileHandle.IsClosed) return;
            try { if (!finished) DeleteOwned(stream.SafeFileHandle); }
            finally { finished = true; await stream.DisposeAsync().ConfigureAwait(false); }
        }
    }
}

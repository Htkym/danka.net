using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Owns the process-wide SQLite provider and opens encrypted, non-pooled connections.</summary>
public static class EncryptedSqlite
{
    public const string NativeSha256 = "5030DECC6D914539E3B9B7E28AA4F6DE1E7161DAC6FD4B21EB02E6754D9B175E";
    public const string CryptoProfile = "sqlite3mc-2.5.1-chacha20-raw256-v1";
    private static readonly Lazy<bool> Initialized = new(Initialize);

    public static SqliteConnection Open(string path, ReadOnlySpan<byte> key, bool create = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (key.Length != 32) throw new ArgumentException("A 256-bit database key is required.", nameof(key));
        _ = Initialized.Value;
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path), Password = "raw:" + Convert.ToHexString(key), Pooling = false,
            ForeignKeys = true, Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            DefaultTimeout = 5
        }.ToString());
        try
        {
            connection.Open();
            connection.EnableExtensions(false);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_schema;";
            command.ExecuteScalar(); // Force authentication even when the caller does not issue a query.
            command.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA temp_store=MEMORY; PRAGMA synchronous=FULL; PRAGMA secure_delete=ON;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private static bool Initialize()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("This build uses the verified Windows x64 SQLite3MC library.");
        var path = Path.Combine(AppContext.BaseDirectory, "danka_sqlite3mc.dll");
        using var file = File.OpenRead(path);
        if (!Convert.ToHexString(SHA256.HashData(file)).Equals(NativeSha256, StringComparison.Ordinal))
            throw new InvalidDataException("The SQLite library does not match the verified dependency.");
        SQLitePCL.SQLite3Provider_dynamic_cdecl.Setup("danka_sqlite3mc", new NativeFunctions(path));
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_dynamic_cdecl());
        SQLitePCL.raw.FreezeProvider();
        return true;
    }

    private sealed class NativeFunctions(string path) : SQLitePCL.IGetFunctionPointer
    {
        // The provider stores these function pointers for the lifetime of the process.
        private readonly nint _handle = NativeLibrary.Load(path);
        public nint GetFunctionPointer(string name) => NativeLibrary.TryGetExport(_handle, name, out var address) ? address : 0;
    }
}

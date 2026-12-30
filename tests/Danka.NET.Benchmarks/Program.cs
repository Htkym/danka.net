using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Benchmarks;
using Danka.NET.Infrastructure.Storage;

if (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration != "Release" ||
    RuntimeInformation.ProcessArchitecture != Architecture.X64)
    throw new InvalidOperationException("Use Release x64.");
var options = new JsonSerializerOptions { WriteIndented = true };
if (args is ["prepare", var destination, "1000" or "3000"])
{
    var target = Directory.CreateDirectory(destination).FullName;
    if (Directory.EnumerateFileSystemEntries(target).Any()) throw new InvalidOperationException("Choose an empty directory.");
    var profile = await Temple.CreateAsync(target, int.Parse(args[2]));
    var json = JsonSerializer.Serialize(profile, options);
    File.WriteAllText(Path.Combine(target, "temple.json"), json);
    Console.WriteLine(json);
    return;
}
if (args is ["measure" or "visit" or "tree", var source, var report])
{
    if (Path.Exists(report)) throw new InvalidOperationException("Choose a new report path.");
    var root = Path.GetFullPath(source);
    var visit = args[0] == "visit";
    var seed = Path.Combine(root, "data");
    var temple = JsonSerializer.Deserialize<Temple>(File.ReadAllText(Path.Combine(root, "temple.json"))) ?? throw new InvalidDataException();
    var run = Directory.CreateDirectory(Path.Combine(root, "sample-" + Guid.NewGuid().ToString("N")));
    try
    {
        foreach (var file in Directory.EnumerateFiles(seed, "*", new EnumerationOptions
            { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
        {
            var copy = Path.Combine(run.FullName, Path.GetRelativePath(seed, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
            if (visit)
            {
                using var original = File.OpenRead(file);
                using var duplicate = File.OpenRead(copy);
                if (!SHA256.HashData(original).AsSpan().SequenceEqual(SHA256.HashData(duplicate)))
                    throw new InvalidDataException("Workspace copy mismatch.");
            }
        }
        var measurement = new Measurements(temple, root, run.FullName);
        var samples = args[0] switch
        {
            "tree" => await measurement.FamilyTreesAsync(),
            "visit" => await measurement.FirstVisitAsync(),
            _ => await measurement.RunAsync()
        };
        var result = new
        {
            Build = typeof(WorkspaceBootstrap).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            Platform = "Release-x64", Runtime = RuntimeInformation.FrameworkDescription, Crypto = EncryptedSqlite.CryptoProfile,
            Machine = Environment.MachineName, Temple = temple, Samples = samples, Errors = 0
        };
        using var stream = File.Open(report, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, result, options);
        Console.WriteLine($"errors = 0 | {report}");
    }
    finally
    {
        if (run.Parent?.FullName == new DirectoryInfo(root).FullName && run.Name.StartsWith("sample-", StringComparison.Ordinal))
            run.Delete(recursive: true);
    }
    return;
}
throw new ArgumentException("prepare <empty-directory> <1000|3000> or (measure|visit|tree) <prepared-directory> <new-report.json>");

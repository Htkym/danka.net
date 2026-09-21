using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;

var mode = args[0];
var phase = args[1];
var existing = bool.Parse(args[2]);
var root = Path.GetFullPath(args[3]);
var target = Path.Combine(root, "target");
const string password = "Crash-Probe-Fictional-Only!";
var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
if (mode == "crash")
{
    Directory.CreateDirectory(root);
    var source = Path.Combine(root, "source"); Directory.CreateDirectory(source);
    Directory.CreateDirectory(target);
    await using var manager = new LocalWorkspaceManager(bootstrap, new PasswordCredentials());
    var created = await manager.CreateAsync(source, new("架空復旧元", true, "admin", "試験管理者", password));
    if (existing)
    {
        var old = await bootstrap.CreateAsync(target, new("架空旧世代", true, "old", "試験旧管理者", password));
        old.Workspace.Dispose();
        File.Copy(Path.Combine(target, "workspace.json"), Path.Combine(root, "old-pointer.json"));
    }
    var archive = Path.Combine(root, "source.dankaexport");
    await using (var staged = await new WorkspaceArchiveWriter(manager).StagePortableAsync(archive, created.RecoveryCode, default)) staged.Complete();
    var checkpoint = (Action<string>)(stage =>
    {
        if (stage != phase) return;
        using (var signal = new FileStream(Path.Combine(root, "checkpoint.txt"), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(stage);
            signal.Write(bytes); signal.Flush(true);
        }
        // Kill this worker, without running restore's catch/finally cleanup.
        Process.GetCurrentProcess().Kill();
        Thread.Sleep(Timeout.Infinite);
    });
    typeof(WorkspaceBootstrap).GetProperty("RestoreCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(bootstrap, checkpoint);
    var restored = await bootstrap.RestoreAsync(target, new(archive, created.RecoveryCode, "admin", password, "架空中断試験", existing,
        existing ? "old" : null, existing ? password : null), confirmRecoveryCode: static (_, _) => ValueTask.FromResult(true));
    restored.Workspace.Dispose();
    throw new InvalidOperationException("The process did not reach its checkpoint.");
}
if (File.ReadAllText(Path.Combine(root, "checkpoint.txt")) != phase) throw new InvalidOperationException("Missing checkpoint.");
if (!existing && phase == "Preparing")
{
    try { using var invalid = await bootstrap.OpenAsync(target); throw new InvalidOperationException("Opened incomplete generation."); }
    catch (UseCaseException error) when (error.Code == "WORKSPACE_RESTORE_INTERRUPTED") { }
    if (File.Exists(Path.Combine(target, "workspace.json"))) throw new InvalidOperationException("Published incomplete generation.");
    Console.WriteLine($"PASS {phase} fresh: incomplete generation refused after process termination");
    return;
}
using var workspace = await bootstrap.OpenAsync(target);
var expectedPath = existing && phase != "Published" ? Path.Combine(root, "old-pointer.json") : Path.Combine(root, "source", "workspace.json");
using var expected = JsonDocument.Parse(File.ReadAllText(expectedPath));
var datasetId = expected.RootElement.GetProperty("DatasetId").GetGuid();
if (workspace.DatasetId != datasetId) throw new InvalidOperationException("Wrong generation selected.");
if (existing && phase != "Published" && workspace.GenerationId != expected.RootElement.GetProperty("GenerationId").GetGuid())
    throw new InvalidOperationException("Previous generation changed.");
Console.WriteLine($"PASS {phase} {(existing ? "replacement" : "fresh")}: {(existing && phase != "Published" ? "old" : "verified new")} generation reopened");

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using R3;

namespace Zen.Mvvm.Comparison;

internal static class Program
{
    private sealed record Sample(string Library, string Scenario, int Iteration, int Operations, double NanosecondsPerOperation, double BytesPerOperation, long Checksum);
    private static readonly string[] Libraries = ["Zen", "Toolkit", "ReactiveProperty", "R3"];
    private static readonly string[] Scenarios = ["construct", "subscribe-current", "notify-distinct", "notify-equal", "transform", "sync-command", "consumer-async-wait"];

    public static async Task Main(string[] args)
    {
        var output = args.Length == 2 && args[0] == "--output" ? args[1] : "artifacts/benchmarks";
        Directory.CreateDirectory(output);
        SaveSourceEvidence(output);
        var rows = new List<Sample>();
        for (var iteration = -2; iteration < 7; iteration++)
        {
            for (var offset = 0; offset < Libraries.Length; offset++)
            {
                var library = Libraries[(offset + iteration + 4) % 4];
                foreach (var scenario in Scenarios)
                {
                    var sample = await Measure(library, scenario, iteration);
                    if (iteration >= 0) rows.Add(sample);
                }
            }
            Console.WriteLine(iteration < 0 ? $"warmup {iteration + 3}/2" : $"sample {iteration + 1}/7");
        }
        await File.WriteAllLinesAsync(Path.Combine(output, "runtime.csv"), new[] { "library,scenario,iteration,operations,ns_per_operation,bytes_per_operation,checksum" }
            .Concat(rows.Select(row => FormattableString.Invariant($"{row.Library},{row.Scenario},{row.Iteration},{row.Operations},{row.NanosecondsPerOperation:F3},{row.BytesPerOperation:F3},{row.Checksum}"))));
        var generatorRows = MeasureGenerators();
        await File.WriteAllTextAsync(Path.Combine(output, "generators.json"), JsonSerializer.Serialize(generatorRows, new JsonSerializerOptions { WriteIndented = true }));
        await File.WriteAllTextAsync(Path.Combine(output, "environment.json"), JsonSerializer.Serialize(new
        {
            capturedUtc = DateTimeOffset.UtcNow, framework = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            processors = Environment.ProcessorCount, stopwatchFrequency = Stopwatch.Frequency,
            tieredCompilation = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
            command = Environment.CommandLine, zenCommit = GitRevision("../zen.mvvm"), dankaCommit = GitRevision("."),
            packages = new { Toolkit = "8.4.2", ReactiveProperty = "9.9.0", R3 = "1.3.1", Roslyn = "5.0.0" },
            warmups = 2, samples = 7, generatorProperties = 100, sourceEvidence = "git-status.txt, git-diff.txt, source-sha256.json and assembly-sha256.json identify the measured inputs."
        }, new JsonSerializerOptions { WriteIndented = true }));
        var summaries = new List<string> { "# 計測結果", "", "同一プロセス・7回の中央値。時間と割当は操作1回あたり。対象と補助コードはREADMEを参照。", "", "| 実装 | 操作 | ns 中央値 | ns 最小..最大 | B 中央値 |", "|---|---|---:|---:|---:|" };
        foreach (var group in rows.GroupBy(row => (row.Library, row.Scenario)))
        {
            var time = group.Select(row => row.NanosecondsPerOperation).Order().ToArray();
            var bytes = group.Select(row => row.BytesPerOperation).Order().ToArray();
            summaries.Add(FormattableString.Invariant($"| {group.Key.Library} | {group.Key.Scenario} | {time[3]:F2} | {time[0]:F2}..{time[^1]:F2} | {bytes[3]:F2} |"));
        }
        summaries.AddRange(["", "Toolkitのcurrent値購読とtransformはPropertyChangedの手動アダプタ。consumer-async-waitは共通Task.Yield消費側を含み、非同期コマンド比較ではない。GCの非同期列はプロセス全体の割当で、背景処理を含みうる。", "", "生成器の生データとコード量はgenerators.json。ReactiveProperty/R3に相当するプロパティ生成器はないためN/A。優劣を別の入力・端末へ一般化しない。"]);
        await File.WriteAllLinesAsync(Path.Combine(output, "summary.md"), summaries);
        Console.WriteLine($"Results: {Path.GetFullPath(output)}");
    }

    private static async Task<Sample> Measure(string library, string scenario, int iteration)
    {
        var operations = scenario switch { "construct" or "subscribe-current" => 100_000, "consumer-async-wait" => 10_000, _ => 1_000_000 };
        if (scenario == "construct")
        {
            var factory = StateCase.Factory(library);
            var values = new object[operations];
            var initialBytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < operations; i++) values[i] = factory();
            var nanoseconds = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - initialBytes;
            foreach (var value in values) if (value is IDisposable disposable) disposable.Dispose();
            GC.KeepAlive(values);
            return new(library, scenario, iteration, operations, nanoseconds / operations, (double)allocated / operations, 0);
        }
        if (scenario == "sync-command")
        {
            long commandCalls = 0;
            using var command = new CommandCase(library, () => commandCalls++);
            var initialBytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < operations; i++) command.Command.Execute(null);
            var nanoseconds = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - initialBytes;
            if (commandCalls != operations) throw new InvalidOperationException($"{library}/{scenario}: calls={commandCalls}");
            return new(library, scenario, iteration, operations, nanoseconds / operations, (double)allocated / operations, commandCalls);
        }
        using var state = new StateCase(library);
        if (scenario == "subscribe-current") state.Value = 7;
        long checksum = 0; long calls = 0;
        IDisposable? subscription = null;
        Task pending = Task.CompletedTask;
        if (scenario is "notify-distinct" or "notify-equal" or "transform")
            subscription = state.Subscribe(value => { checksum += value; calls++; }, scenario == "transform");
        if (scenario == "consumer-async-wait")
            subscription = state.Subscribe(value => { if (value != 0) pending = ConsumeAsync(value); });
        using var cleanup = subscription;
        checksum = 0; calls = 0;
        var beforeBytes = scenario == "consumer-async-wait" ? GC.GetTotalAllocatedBytes(true) : GC.GetAllocatedBytesForCurrentThread();
        var started = Stopwatch.GetTimestamp();
        switch (scenario)
        {
            case "subscribe-current":
                for (var i = 0; i < operations; i++) { using var next = state.Subscribe(value => { checksum += value; calls++; }); }
                break;
            case "notify-distinct": case "transform":
                for (var i = 1; i <= operations; i++) state.Value = i;
                break;
            case "notify-equal":
                for (var i = 0; i < operations; i++) state.Value = 0;
                break;
            case "consumer-async-wait":
                for (var i = 1; i <= operations; i++) { state.Value = i; await pending; }
                break;
        }
        var elapsed = Stopwatch.GetElapsedTime(started).TotalNanoseconds;
        var bytes = (scenario == "consumer-async-wait" ? GC.GetTotalAllocatedBytes(true) : GC.GetAllocatedBytesForCurrentThread()) - beforeBytes;
        var expectedCalls = scenario is "construct" or "notify-equal" ? 0 : operations;
        if (calls != expectedCalls) throw new InvalidOperationException($"{library}/{scenario}: calls={calls}, expected={expectedCalls}");
        if (scenario == "subscribe-current" && checksum != (long)operations * 7)
            throw new InvalidOperationException($"{library}/{scenario}: incorrect current value checksum {checksum}");
        if (scenario is "notify-distinct" or "transform" or "consumer-async-wait")
        {
            var expectedSum = (long)operations * (operations + 1) / 2 + (scenario == "transform" ? operations : 0);
            if (checksum != expectedSum) throw new InvalidOperationException($"{library}/{scenario}: checksum={checksum}, expected={expectedSum}");
        }
        return new(library, scenario, iteration, operations, elapsed / operations, (double)bytes / operations, checksum);

        async Task ConsumeAsync(int value) { await Task.Yield(); checksum += value; calls++; }
    }

    private static List<object> MeasureGenerators()
    {
        var rows = new List<object>();
        var options = new CSharpParseOptions(LanguageVersion.CSharp14);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        var compilations = new Dictionary<string, CSharpCompilation>();
        foreach (var name in new[] { "Zen", "Toolkit" })
        {
            var header = name == "Zen" ? "using Zen.Mvvm; [ViewModel] public partial class Example {" : "using CommunityToolkit.Mvvm.ComponentModel; public partial class Example : ObservableObject {";
            var attribute = name == "Zen" ? "Observable" : "ObservableProperty";
            var source = header + string.Join("\n", Enumerable.Range(0, 100).Select(i => $"[{attribute}] public partial int P{i} {{ get; set; }}")) + "}";
            var tree = CSharpSyntaxTree.ParseText(source, options);
            compilations[name] = CSharpCompilation.Create("Measured", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }
        for (var iteration = -2; iteration < 7; iteration++)
        {
            foreach (var name in iteration % 2 == 0 ? new[] { "Zen", "Toolkit" } : new[] { "Toolkit", "Zen" })
            {
                var compilation = compilations[name];
                IIncrementalGenerator generator = name == "Zen" ? new SourceGenerator.ViewModelGenerator() : new CommunityToolkit.Mvvm.SourceGenerators.ObservablePropertyGenerator();
                GeneratorDriver driver = CSharpGeneratorDriver.Create([generator.AsSourceGenerator()], parseOptions: options);
                foreach (var mode in new[] { "fresh", "cached", "unrelated-edit" })
                {
                    var input = mode == "unrelated-edit" ? compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("internal class Unrelated {}", options)) : compilation;
                    var start = Stopwatch.GetTimestamp();
                    driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                    var milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var errors = output.GetDiagnostics().Concat(diagnostics).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
                    if (errors.Length != 0) throw new InvalidOperationException(string.Join("\n", errors.Select(e => e.ToString())));
                    var generated = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources).ToArray();
                    if (iteration >= 0) rows.Add(new { library = name, mode, iteration, milliseconds, files = generated.Length, characters = generated.Sum(text => text.SourceText.Length) });
                }
            }
        }
        return rows;
    }

    private static string GitRevision(string directory)
        => Git(directory, "rev-parse", "HEAD").Trim();

    private static string Git(string directory, params string[] args)
    {
        var info = new ProcessStartInfo("git") { ArgumentList = { "-C", directory }, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in args) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var result = process.StandardOutput.ReadToEnd(); process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"Git evidence failed: {directory}");
        return result;
    }

    private static void SaveSourceEvidence(string output)
    {
        var hashes = new SortedDictionary<string, string>();
        var statuses = new List<string>();
        var diffs = new List<string>();
        foreach (var directory in new[] { ".", "../zen.mvvm" })
        {
            statuses.Add($"{Path.GetFullPath(directory)} HEAD={GitRevision(directory)}\n{Git(directory, "status", "--porcelain=v1")}");
            diffs.Add($"{Path.GetFullPath(directory)}\n{Git(directory, "diff", "HEAD", "--", "src", "benchmarks", "Directory.Build.props", "global.json")}");
            foreach (var file in Git(directory, "ls-files", "--cached", "--others", "--exclude-standard").Split('\n', StringSplitOptions.RemoveEmptyEntries).Distinct())
            {
                if (!(file.StartsWith("src/") || file.StartsWith("benchmarks/") || file is "Directory.Build.props" or "global.json")) continue;
                var path = Path.Combine(directory, file);
                if (File.Exists(path)) hashes[$"{Path.GetFileName(Path.GetFullPath(directory))}/{file}"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            }
        }
        File.WriteAllLines(Path.Combine(output, "git-status.txt"), statuses);
        File.WriteAllLines(Path.Combine(output, "git-diff.txt"), diffs);
        File.WriteAllText(Path.Combine(output, "source-sha256.json"), JsonSerializer.Serialize(hashes, new JsonSerializerOptions { WriteIndented = true }));
        var assemblies = Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll").ToDictionary(file => Path.GetFileName(file), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
        File.WriteAllText(Path.Combine(output, "assembly-sha256.json"), JsonSerializer.Serialize(assemblies, new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed class StateCase : IDisposable
    {
        private readonly object _state;
        private readonly Action<int> _set;
        private readonly Func<Action<int>, bool, IDisposable> _subscribe;
        public static Func<object> Factory(string library) => library switch
        {
            "Zen" => static () => new ZenHolder(),
            "Toolkit" => static () => new ToolkitHolder(),
            "ReactiveProperty" => static () => new Reactive.Bindings.ReactiveProperty<int>(System.Reactive.Concurrency.ImmediateScheduler.Instance, 0),
            "R3" => static () => new R3.ReactiveProperty<int>(0),
            _ => throw new ArgumentOutOfRangeException(nameof(library))
        };
        public StateCase(string library)
        {
            _state = Factory(library)();
            switch (_state)
            {
                case ZenHolder zen:
                    _set = value => zen.Value = value;
                    _subscribe = (callback, transform) => {
                    var stream = (IObservable<int>)zen.ObserveValue();
                    if (transform) stream = ObservableExtensions.Select(stream, static value => value + 1);
                    return ObservableExtensions.Subscribe(stream, callback);
                    }; break;
                case ToolkitHolder toolkit:
                    _set = value => toolkit.Value = value;
                    _subscribe = (callback, transform) => {
                    PropertyChangedEventHandler handler = (_, args) => { if (args.PropertyName == nameof(ToolkitHolder.Value)) callback(toolkit.Value + (transform ? 1 : 0)); };
                    toolkit.PropertyChanged += handler; callback(toolkit.Value + (transform ? 1 : 0));
                    return Disposable.Create(() => toolkit.PropertyChanged -= handler);
                    }; break;
                case Reactive.Bindings.ReactiveProperty<int> reactive:
                    _set = value => reactive.Value = value;
                    _subscribe = (callback, transform) => {
                    IObservable<int> rx = reactive;
                    if (transform) rx = System.Reactive.Linq.Observable.Select(rx, static value => value + 1);
                    return System.ObservableExtensions.Subscribe(rx, callback);
                    }; break;
                case R3.ReactiveProperty<int> r3:
                    _set = value => r3.Value = value;
                    _subscribe = (callback, transform) => {
                    R3.Observable<int> r3stream = r3;
                    if (transform) r3stream = r3stream.Select(static value => value + 1);
                    return r3stream.Subscribe(callback);
                    }; break;
                default: throw new InvalidOperationException(library);
            }
        }
        public int Value { set => _set(value); }
        public IDisposable Subscribe(Action<int> callback, bool transform = false) => _subscribe(callback, transform);
        public void Dispose() { if (_state is IDisposable disposable) disposable.Dispose(); }
    }

    private sealed class CommandCase : IDisposable
    {
        public ICommand Command { get; }
        private readonly IDisposable? _subscription;
        public CommandCase(string library, Action action)
        {
            switch (library)
            {
                case "Zen": Command = new RelayCommand(action); break;
                case "Toolkit": Command = new CommunityToolkit.Mvvm.Input.RelayCommand(action); break;
                case "ReactiveProperty":
                    var rx = new Reactive.Bindings.ReactiveCommand(); Command = rx;
                    _subscription = System.ObservableExtensions.Subscribe(rx, _ => action()); break;
                default:
                    var r3 = new R3.ReactiveCommand(); Command = r3;
                    _subscription = r3.Subscribe(_ => action()); break;
            }
        }
        public void Dispose() { _subscription?.Dispose(); if (Command is IDisposable disposable) disposable.Dispose(); }
    }
}

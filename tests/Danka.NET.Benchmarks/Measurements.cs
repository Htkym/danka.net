using System.Diagnostics;
using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Security;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Pdf;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using UglyToad.PdfPig;

namespace Danka.NET.Benchmarks;

internal sealed record Measurement(string Name, double Ms, int Rows, long Bytes, int? Connections, int? Selects, int Gen0);

internal sealed class Measurements(Temple temple, string directory, string workspace)
{
    private readonly List<Measurement> results = [];
    private readonly PasswordCredentials passwords = new();

    public async Task<IReadOnlyList<Measurement>> FamilyTreesAsync()
    {
        await using var manager = new LocalWorkspaceManager(new WorkspaceBootstrap(passwords), passwords);
        using var session = new AuthenticationSession(manager);
        await OpenAsync(manager, session, "cold.");
        var homes = await new HouseholdService(manager, session).ListAsync();
        Require(homes.Count == temple.Households, "Roster before family tree");
        var service = new GenealogyService(manager, session);
        using var queries = new Queries();
        foreach (var index in new[] { 0, 1, 127, 499, 750, 999 })
        {
            await Measure(index == 0 ? "warmup.family-tree" : "family-tree", async () =>
            {
                var tree = await service.GetAsync(new(Temple.Home(index)));
                return FamilyTreeLayout.Calculate(tree.Members, tree.Connections);
            }, layout =>
            {
                Require(layout.Cards.Count == 6 && layout.Cards.Values.Count(c => c.Member.DharmaNameRaw != null) == 5 &&
                    layout.Cards.Values.All(c => c.Generation >= 0) && layout.Segments.Count > 0, "Family tree");
                return (layout.Cards.Count, 0);
            }, queries);
        }
        Require(results.Where(r => r.Name == "family-tree").All(r => r.Ms <= 100), "Family tree exceeded 100 ms");
        return results;
    }

    public async Task<IReadOnlyList<Measurement>> FirstVisitAsync()
    {
        await using var manager = new LocalWorkspaceManager(new WorkspaceBootstrap(passwords), passwords);
        using var session = new AuthenticationSession(manager);
        await OpenAsync(manager, session, "cold.");
        var settings = new DirectorySettingsService(manager, session);
        var initial = await settings.GetAsync();
        var households = await new HouseholdService(manager, session).ListAsync();
        Require(households.Count == temple.Households && initial.ContentChangeSequence == (await settings.GetAsync()).ContentChangeSequence,
            "Initial roster and directory");
        var reader = new ReadQueries(manager, session);
        using var queries = new Queries();
        await MeasureBurials("first.", reader, queries);
        await MeasureBurials("", reader, queries);
        return results;
    }

    public async Task<IReadOnlyList<Measurement>> RunAsync()
    {
        await using (var cold = new LocalWorkspaceManager(new WorkspaceBootstrap(passwords), passwords))
        using (var login = new AuthenticationSession(cold))
            await OpenAsync(cold, login, "cold.");
        await using var manager = new LocalWorkspaceManager(new WorkspaceBootstrap(passwords), passwords);
        using var session = new AuthenticationSession(manager, idleTimeout: TimeSpan.FromHours(2));
        await OpenAsync(manager, session, "");
        var reader = new ReadQueries(manager, session);
        var households = new HouseholdService(manager, session);
        var people = new PersonService(manager, session);
        var admin = new AdminSecurityService(manager, session, passwords);
        var memorial = new MemorialService(manager, session);
        var images = new MapImageService(manager, session, manager);
        var maps = new MapService(manager, session, manager);
        var archives = new WorkspaceArchiveWriter(manager);
        var protection = new WorkspaceProtectionService(manager, session, archives, manager);
        var backups = (await protection.GetOverviewAsync()).Runs;
        Require(backups.Count == temple.Backups && backups.All(run => run.Status == MaintenanceStatus.Succeeded &&
            run.Trigger == MaintenanceTrigger.Scheduled && run.ErrorCode is null), "Backup inventory");
        var output = Path.Combine(directory, "backups");
        Require(backups.All(run => Path.GetDirectoryName(run.OutputReference) == output), "Unexpected archive path");
        var plots = Enumerable.Range(0, 1000).Select(i => new MapShapeDraft(Guid.NewGuid(),
            new MapRectangle(50 * (i % 40) + 5, 80 * (i / 40) + 5, 40, 70), Temple.Space(i), null, i)).ToArray();
        var guide = new VisitorGuide(Background.Side, Background.Side,
            plots.Select(plot => new VisitorGuideShape(plot.ShapeId, plot.Bounds)).ToArray(),
            plots[^1].ShapeId, Entrance: new(12, 2020));
        var pdf = new GuidePdfRenderer();

        foreach (var phase in new[] { "warmup.", "" })
        {
            using (var queries = new Queries())
            {
                await MeasureBurials(phase, reader, queries);
                await Measure(phase + "household.list", () => households.ListAsync().AsTask(), rows =>
                {
                    Require(rows.Count == temple.Households && rows.All(h => h.RepresentativeName is not null && h.RepresentativeReading == "かくう たろう" && h.LinkedDeceasedCount == 5), "Households");
                    return (rows.Count, 0);
                }, queries);
                await Measure(phase + "household.search", () => households.ListAsync("架空山田").AsTask(), rows =>
                {
                    Require(rows.Count == temple.Households / 10 && rows.All(h => h.DisplayNameRaw.StartsWith("架空山田")), "Household search");
                    return (rows.Count, 0);
                }, queries);
                await Measure(phase + "people.list", () => people.ListAsync().AsTask(), rows =>
                {
                    Require(rows.Count == temple.Households + temple.Deceased &&
                        rows.Count(p => p.DharmaNameRaw is not null) == temple.Deceased, "People");
                    return (rows.Count, 0);
                }, queries);
                await Measure(phase + "audit.search", () => admin.GetAuditEventsAsync(new(1000, Conditions:
                    new(Entity: nameof(Household), Action: "Update"))).AsTask(), rows =>
                {
                    Require(rows.Count == 50 && rows.All(r => r.Sequence < 1000 && r.EntityType == nameof(Household) &&
                        r.Action == "Update") && rows.SequenceEqual(rows.OrderByDescending(r => r.Sequence)), "Audit page");
                    return (rows.Count, 0);
                }, queries);
                await Measure(phase + "deceased.list", reader.DeathsAsync, VerifyDeaths, queries);
                await Measure(phase + "memorial.calculate", () => memorial.CalculateAsync(2026, Temple.Rule).AsTask(), batch =>
                {
                    Require(batch.Candidates.Count == temple.Deceased / 5 && batch.UnresolvedRecords.Count == temple.Deceased / 100 &&
                        batch.Candidates.All(c => c.DeathYear + c.YearOffset == 2026 && c.Households.Count == 1 && c.DharmaName is not null), "Memorial candidates");
                    return (batch.Candidates.Count, 0);
                }, queries);
            }

            using var image = await Measure(phase + "asset.decrypt", () => images.ReadAsync(temple.ImageId).AsTask(), data =>
            {
                Require(data.PngBytes.Length == temple.ImageBytes && Convert.ToHexString(SHA256.HashData(data.PngBytes.Span)) == temple.ImageHash,
                    "Decrypted background");
                return (1, data.PngBytes.Length);
            });
            foreach (var background in new[] { false, true })
            {
                var page = background ? guide with { Background = new(image.PngBytes.ToArray(), 1, new(0, 0)) } : guide;
                await Measure(phase + (background ? "pdf.background" : "pdf.plain"), () => Task.FromResult(pdf.Render(page)), bytes =>
                {
                    using var document = PdfDocument.Open(bytes);
                    var map = document.GetPage(1);
                    Require(document.NumberOfPages == 1 && map.Text.Contains("墓所案内", StringComparison.Ordinal) &&
                        map.NumberOfImages == (background ? 1 : 0) && bytes.Length > 0, "Visitor PDF");
                    return (1, bytes.Length);
                });
            }

            var draft = new SaveMapDraft(Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid(), 0, Temple.Site, "架空墓地",
                new(Background.Side, Background.Side, plots, new(temple.ImageId, 1, 0, 0)));
            var saved = await Measure(phase + "map.save", () => maps.SaveDraftAsync(draft).AsTask(), result =>
            {
                Require(result.Revision == 1 && result.RevisionId == draft.RevisionId, "Draft revision");
                return (plots.Length, 0);
            });
            await Measure(phase + "map.diagnostics", () => maps.DiagnosticsAsync(saved.RevisionId).AsTask(), issues =>
            {
                Require(issues.Count == temple.Households && issues.Count(item => item.Code == "NeedsReview") == plots.Length &&
                    issues.Count(item => item.Code == "SpaceWithoutShape") == temple.Households - plots.Length, "Map diagnostics");
                return (issues.Count, 0);
            });
            var publication = await Measure(phase + "map.publish", () => maps.PublishAsync(new(Guid.NewGuid(), saved.RevisionId,
                saved.Revision)).AsTask(), published =>
            {
                Require(published.Revision > saved.Revision && published.RevisionId == saved.RevisionId, "Published revision");
                return (plots.Length, 0);
            });
            var published = await maps.RevisionAsync(saved.RevisionId);
            Require(published?.Status == MapRevisionStatus.Published && published.Content.Shapes.Count == plots.Length, "Stored shapes");

            var replacement = draft with
            {
                OperationId = Guid.NewGuid(), RevisionId = Guid.NewGuid(), ExpectedDocumentRevision = publication.DocumentRevision,
                BaseRevisionId = publication.RevisionId,
                Content = draft.Content with
                {
                    Shapes = plots.Select((plot, index) => index % 10 == 0 ? plot with { ShapeId = Guid.NewGuid() } : plot).ToArray()
                }
            };
            await Measure(phase + "map.revise", () => maps.SaveDraftAsync(replacement).AsTask(), result =>
            {
                Require(result.Revision == 1 && result.RevisionId == replacement.RevisionId, "Revised map");
                return (plots.Length, 0);
            });
            var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".dankabackup");
            var stage = archives.StageBackupAsync(temporary, default);
            try
            {
                Require(!stage.IsCompleted, "Background backup did not overlap");
                await Measure(phase + "deceased.duringBackup", reader.DeathsAsync, VerifyDeaths);
            }
            finally
            {
                await using var staged = await stage;
                Require(staged.Result.BytesWritten >= temple.BackupBytes / temple.Backups, "Concurrent backup size");
            }
            Require(!File.Exists(temporary), "Unpublished backup");
            await Measure(phase + "retention", () => archives.PruneAutomaticBackupsAsync(output, backups[0].Id,
                backups, temple.Backups, default).AsTask(), result =>
            {
                Require(result.WarningCode is null && result.DeletedRunIds.Count == 0 &&
                    backups.Sum(run => new FileInfo(run.OutputReference!).Length) == temple.BackupBytes, "Retention");
                return (temple.Backups, temple.BackupBytes);
            });
        }
        return results;
    }

    private async Task MeasureBurials(string phase, ReadQueries reader, Queries queries)
    {
        await Measure(phase + "burial.list", () => reader.BurialsAsync(""), rows =>
        {
            Require(rows.Holders == temple.Occupied && rows.Ids.ToHashSet().SetEquals(
                Enumerable.Range(0, temple.Households).Select(Temple.Space)) && rows.Ids.Length == temple.Households, "Burial list");
            return (rows.Ids.Length, 0);
        }, queries);
        await Measure(phase + "burial.search", () => reader.BurialsAsync("架空山田"), rows =>
        {
            Require(rows.Holders == temple.Households / 10 && rows.Ids.Length == rows.Holders &&
                rows.Ids.ToHashSet().SetEquals(Enumerable.Range(0, rows.Holders).Select(i => Temple.Space(i * 10 + 1))), "Burial search");
            return (rows.Ids.Length, 0);
        }, queries);
    }

    private (int, long) VerifyDeaths(Guid[] ids)
    {
        Require(ids.Length == temple.Deceased && ids.ToHashSet().SetEquals(Enumerable.Range(0, temple.Deceased).Select(Temple.Record)), "Death register");
        return (ids.Length, 0);
    }

    private async Task OpenAsync(LocalWorkspaceManager manager, AuthenticationSession session, string phase)
    {
        await Measure(phase + "open", async () =>
        {
            await manager.OpenAsync(workspace);
            return manager.IsOpen && manager.IsDemo;
        }, opened =>
        {
            Require(opened, "Demo workspace");
            return (1, 0);
        });
        await Measure(phase + "login", () => session.SignInAutomaticallyAsync().AsTask(), user =>
        {
            Require(user.Role == UserRole.Administrator && user.DisplayName == "架空管理者", "Automatic sign-in");
            return (1, 0);
        });
    }

    private async Task<T> Measure<T>(string name, Func<Task<T>> run, Func<T, (int Count, long Bytes)> validate, Queries? queries = null)
    {
        var collections = GC.CollectionCount(0);
        var start = Stopwatch.GetTimestamp();
        var value = await run();
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var gen0 = GC.CollectionCount(0) - collections;
        var observed = queries?.ReadAndReset();
        var (rows, bytes) = validate(value);
        if (observed.HasValue) Require(observed.Value.Selects > 0, "Missing SQL observations");
        results.Add(new(name, ms, rows, bytes, observed?.Connections, observed?.Selects, gen0));
        Console.WriteLine($"{name,-32} {ms,10:F2} ms | {rows} rows | {bytes} bytes | {observed?.Connections} connections | {observed?.Selects} SELECTs");
        return value;
    }

    private static void Require(bool valid, string operation)
    {
        if (!valid) throw new InvalidDataException($"Benchmark verification failed: {operation}");
    }
}

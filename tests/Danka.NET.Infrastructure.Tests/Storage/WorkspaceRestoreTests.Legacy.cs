using System.IO.Compression;
using CsCheck;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed partial class WorkspaceRestoreTests
{
    [Theory]
    [InlineData("dankabackup")]
    [InlineData("dankaexport")]
    public async Task Beta1ArchivesPreserveOriginalTextAndRejectDamagedCopies(string extension)
    {
        var samples = Path.Combine(AppContext.BaseDirectory, "Storage", "Fixtures");
        var archive = Path.Combine(samples, "beta1." + extension);
        var code = await File.ReadAllTextAsync(Path.Combine(samples, "fictional.txt"));
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        var root = Directory.CreateTempSubdirectory("Danka.Legacy.");
        try
        {
            var target = root.CreateSubdirectory("workspace").FullName;
            var setup = new WorkspaceRestoreSetup(archive, code, "admin", ReplacementPassword);
            using (var restored = (await bootstrap.RestoreAsync(target, setup, confirmRecoveryCode: ConfirmRecoveryCode)).Workspace)
            using (var db = restored.Database.OpenContext())
            {
                Assert.Equal(DatasetMetadata.CurrentSchemaVersion, db.Set<DatasetMetadata>().Single().SchemaVersion);
                Assert.Equal(RestoreFixture.HouseholdName, db.Set<Household>().Single().DisplayNameRaw);
                Assert.Contains(db.Set<Person>(), p => p.NoteRaw == RestoreFixture.PersonNote);
                var name = Assert.Single(db.Set<DharmaNameRecord>());
                Assert.Equal("法名", name.NameRaw);
                Assert.Equal(DharmaNameKind.Unspecified, name.Kind);
                Assert.Null(name.GrantedOn);
                Assert.Null(name.NoteRaw);
                Assert.Null(name.ChangeReasonRaw);
                Assert.NotEmpty(db.Set<MapShape>());
                var right = db.Set<BurialRight>().Single();
                Assert.Null(right.EndedOn);
                Assert.Null(right.PredecessorId);
                var burial = db.Set<IntermentRecord>().Single();
                Assert.Equal(IntermentKind.Main, burial.IntermentKind);
                Assert.Null(burial.PredecessorId);
                Assert.Null(burial.EndedOn);
                Assert.Equal("納骨原文", burial.IntermentDate?.RawText);
                Assert.All(db.Set<MapShape>(), shape =>
                {
                    Assert.Equal(ShapeKind.Rectangle, shape.ShapeKind);
                    Assert.Null(shape.Polygon);
                    Assert.Equal(0, shape.RotationDegrees);
                });
                Assert.Empty(db.Set<MapFacility>());
                Assert.Empty(db.Set<CsvImportBatch>());
                Assert.Single(db.Set<DayScheduleRule>());
                Assert.Equal(4, db.Set<TableExportTemplate>().Count(template => template.BuiltInKey != null));
                Assert.Empty(db.Set<KinshipLink>());
                Assert.Equal("A4-landscape", db.Set<GuideTemplateSettings>().Single(t => t.TemplateId == "family-tree").PageProfile);
            }
            var pointer = await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json"));
            var bytes = await File.ReadAllBytesAsync(archive);
            var damaged = Path.Combine(root.FullName, "damaged." + extension);
            var replace = setup with { ArchivePath = damaged, ReplaceExisting = true, ExistingAdministratorLogin = "admin", ExistingAdministratorPassword = ReplacementPassword };
            using var zip = ZipFile.OpenRead(archive);
            var payload = zip.Entries.Where(entry => entry.FullName.EndsWith(".aead", StringComparison.Ordinal)).MaxBy(entry => entry.Length)!;
            using var chunk = new MemoryStream();
            await using (var input = payload.Open()) await input.CopyToAsync(chunk);
            var start = bytes.AsSpan().IndexOf(chunk.ToArray());
            Assert.True(start >= 0);
            await Gen.Int[start, start + (int)chunk.Length - 1].SampleAsync(async position =>
            {
                bytes[position] ^= 1;
                await File.WriteAllBytesAsync(damaged, bytes);
                bytes[position] ^= 1;
                await Assert.ThrowsAnyAsync<UseCaseException>(async () =>
                {
                    using var unexpected = (await bootstrap.RestoreAsync(target, replace, confirmRecoveryCode: ConfirmRecoveryCode)).Workspace;
                });
                Assert.Equal(pointer, await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json")));
                Assert.Single(Directory.GetDirectories(Path.Combine(target, "generations")));
            }, iter: 8, threads: 1);
            using var reopened = await bootstrap.OpenAsync(target);
        }
        finally { root.Delete(recursive: true); }
    }
}

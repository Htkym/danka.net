using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Danka.NET.Infrastructure.Tests.Storage;

internal sealed class WorkspaceFixture : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Danka.NET.WorkspaceTests", Guid.NewGuid().ToString("N"));
    private readonly DatasetKeys keys = DatasetKeys.Create(Guid.NewGuid());
    internal readonly FakeTimeProvider Clock = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
    internal readonly Guid AdministratorId = Guid.NewGuid();
    internal readonly Guid EditorId = Guid.NewGuid();
    internal readonly Guid ViewerId = Guid.NewGuid();
    internal EncryptedDatasetDatabase Database { get; }
    internal AuthenticationSession Session { get; }
    internal SqliteWorkspaceTransactionFactory Transactions { get; }
    internal EncryptedAssetStore CreateAssetStore()
    {
        var assets = Path.Combine(directory, "assets");
        Directory.CreateDirectory(assets);
        return new(assets, keys);
    }

    internal WorkspaceFixture()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "data.db");
        using (var connection = EncryptedSqlite.Open(path, keys.DatabaseKey, true))
        using (var db = new DankaDbContext(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, Clock))
        {
            db.Database.EnsureCreated();
            foreach (var (id, role, login) in new[] { (AdministratorId, UserRole.Administrator, "admin"), (EditorId, UserRole.Editor, "editor"), (ViewerId, UserRole.Viewer, "viewer") })
                db.Add(new AppUser { Id = id, LoginName = login, NormalizedLoginName = login.ToUpperInvariant(), DisplayNameRaw = "架空利用者", Role = role, CredentialHash = "fixture-not-a-password-hash" });
            db.Add(new DatasetMetadata { DatasetId = keys.DatasetId, IsDemo = true, TempleNameRaw = "架空寺院" });
            db.SaveChanges();
        }
        Database = new(path, keys, Clock);
        Transactions = new(Database);
        Session = new(new FixtureGateway(Database), Clock);
    }

    internal async Task SignInAsync(string login = "admin")
    {
        Session.Lock();
        await Session.SignInAsync(login, "unused-fixture-password");
    }

    public void Dispose()
    {
        Session.Dispose(); keys.Dispose();
        // Fixture owns this newly generated directory only.
        Directory.Delete(directory, true);
    }

    // Password verification is covered independently by AuthenticationGatewayTests.
    private sealed class FixtureGateway(EncryptedDatasetDatabase database) : IAuthenticationGateway
    {
        public async ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken)
        {
            await using var db = database.OpenContext();
            return await db.Set<AppUser>().Where(value => value.LoginName == loginName)
                .Select(value => new UserAccess(value.Id, value.DisplayNameRaw, value.Role, value.Status, value.SecurityVersion))
                .SingleOrDefaultAsync(cancellationToken);
        }

        public ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken) => new((UserAccess?)null);
    }
}

using Danka.NET.Application;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Microsoft.Extensions.DependencyInjection;
using Zendiator;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class ZendiatorWorkspaceFlowTests
{
    [Fact, Trait("Acceptance", "T-ARC-01"), Trait("Acceptance", "T-LED-01")]
    public async Task GeneratedRoutesCreateAuthenticateSaveAndQuery()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Danka.NET.RouteTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await using var services = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace()
                .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
            await using var scope = services.CreateAsyncScope();
            var application = scope.ServiceProvider.GetRequiredService<IZendiator>();
            await Assert.ThrowsAsync<UseCaseException>(() => application.SendAsync(new GetHouseholds()).AsTask());
            const string password = "Route-Fixture-Password-Only!";
            await application.SendAsync(new CreateWorkspace(directory, new("架空寺院", true, "admin", "架空管理者", password)));
            await application.SendAsync(new SignIn("admin", password));
            var request = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯", ReadingRaw: "てすと"));
            var result = await application.SendAsync(request);
            Assert.Equal(result, await application.SendAsync(request));
            Assert.Equal(request.HouseholdId, Assert.Single(await application.SendAsync(new GetHouseholds("ﾃｽﾄ"))).Id);
            var person = await application.SendAsync(new SavePerson(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空人物")));
            var subject = await application.SendAsync(new GetDeathSubject(person.Id));
            var record = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(subject.PersonId, subject.NameRaw, new() { RawText = "不詳" }));
            await application.SendAsync(new RegisterDeath(record, subject.Revision, []));
            Assert.Equal(person.Id, (await application.SendAsync(new GetDeceased(record.DeceasedId)))!.Input.PersonId);
        }
        finally { Directory.Delete(directory, true); }
    }
}

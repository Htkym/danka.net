using Danka.NET.Application.Common;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Zendiator.Testing;

namespace Danka.NET.Application.Tests;

public sealed class GenealogyTests
{
    [Fact]
    public async Task InvalidKinshipNeverOpensTheWorkspace()
    {
        var storage = new UnopenedWorkspace();
        using var session = new AuthenticationSession(storage);
        var bus = ZendiatorTest.Create<SaveKinshipHandler>(services: [new GenealogyService(storage, session)]);
        var person = Guid.NewGuid();
        var link = new KinshipLinkInput(person, Guid.NewGuid(), KinshipKind.Spouse);

        async Task<string> Reject(KinshipLinkInput input)
        {
            var request = new SaveKinship(Guid.NewGuid(), 0, [new(Guid.NewGuid(), 0, input)], "登録");
            var error = await Assert.ThrowsAsync<UseCaseException>(() => bus.SendAsync(request).AsTask());
            return error.Code;
        }

        Assert.Equal("KINSHIP_SELF", await Reject(link with { SecondPersonId = person }));
        Assert.Equal("VALIDATION_FAILED", await Reject(link with { SecondPersonId = Guid.Empty }));
        Assert.Equal("VALIDATION_FAILED", await Reject(link with { LineageKind = LineageKind.Adopted }));
        Assert.Equal("VALIDATION_FAILED", await Reject(link with { NoteRaw = "不正\ud800" }));
        Assert.Equal("VALIDATION_FAILED", await Reject(link with { RelationLabelRaw = new string('あ', 129) }));
    }

    private sealed class UnopenedWorkspace : IWorkspaceTransactionFactory, IAuthenticationGateway
    {
        public ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken token) => throw new InvalidOperationException();
        public ValueTask<IWorkspaceReadSnapshot> BeginReadAsync(Guid user, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask<UserAccess?> AuthenticateAsync(string login, string password, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken token) => throw new InvalidOperationException();
    }
}

using Zendiator;

namespace Danka.NET.Application.Security;

public sealed record SignIn(string LoginName, string Password) : ICommand<UserAccess>
{
    public override string ToString() => nameof(SignIn);
}

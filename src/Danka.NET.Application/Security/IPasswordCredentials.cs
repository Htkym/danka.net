using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public interface IPasswordCredentials
{
    string Hash(AppUser user, string password);
    bool Matches(AppUser user, string password);
}

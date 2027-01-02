using System.Security.Cryptography;

namespace Danka.NET.Domain.Text;

public static class HouseholdCodeGenerator
{
    public static string Generate() => "H-" + RandomNumberGenerator.GetString("23456789ABCDEFGHJKMNPQRSTUVWXYZ", 6);
}

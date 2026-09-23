using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Danka.NET.Infrastructure.Security;

/// <summary>Uses the versioned ASP.NET Core Identity format, never a product-specific password hash.</summary>
public sealed class PasswordCredentials : Danka.NET.Application.Security.IPasswordCredentials
{
    private readonly PasswordHasher<AppUser> hasher = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = 210_000
    }));

    public string Hash(AppUser user, string password)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!IsWellFormed(password) || password.EnumerateRunes().Count() < 12)
            throw new UseCaseException("PASSWORD_POLICY", "パスワードは12文字以上、1024文字以下で入力してください。");
        return hasher.HashPassword(user, password);
    }

    public PasswordVerificationResult Verify(AppUser user, string password)
    {
        if (!IsWellFormed(password)) return PasswordVerificationResult.Failed;
        try { return hasher.VerifyHashedPassword(user, user.CredentialHash, password); }
        catch (FormatException) { return PasswordVerificationResult.Failed; }
    }

    public bool Matches(AppUser user, string password) => Verify(user, password) != PasswordVerificationResult.Failed;

    internal string UpgradeVerifiedHash(AppUser user, string password) => hasher.HashPassword(user, password);

    private static bool IsWellFormed(string? password)
    {
        if (password is null || password.Length is < 1 or > 1024) return false;
        try { _ = new UTF8Encoding(false, true).GetByteCount(password); return true; }
        catch (EncoderFallbackException) { return false; }
    }
}

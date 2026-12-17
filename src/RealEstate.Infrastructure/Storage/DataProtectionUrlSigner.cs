using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using RealEstate.Application.Common.Interfaces;

namespace RealEstate.Infrastructure.Storage;

/// <summary>
/// Signed, expiring tokens for private files, built on ASP.NET Core Data Protection (authenticated encryption + key rotation).
/// With several API instances the Data Protection key ring must be shared (e.g. PersistKeysToDbContext / Redis / blob storage).
/// </summary>
internal sealed class DataProtectionUrlSigner(IDataProtectionProvider provider) : IPrivateUrlSigner
{
    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector("RealEstate.PrivateFiles.v1").ToTimeLimitedDataProtector();

    public string CreateToken(string resource, TimeSpan lifetime) => _protector.Protect(resource, lifetime);

    public bool Validate(string resource, string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        try
        {
            return string.Equals(_protector.Unprotect(token), resource, StringComparison.Ordinal);
        }
        catch (CryptographicException)
        {
            return false; // tampered, expired, or signed with a revoked key
        }
    }
}

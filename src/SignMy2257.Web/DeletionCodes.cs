using Microsoft.AspNetCore.DataProtection;
using SignMy2257.Core;

namespace SignMy2257.Web;

/// <summary>A code to show, with the sealed ticket the form sends back.</summary>
public sealed record DeletionChallenge(string Code, string Ticket);

/// <summary>
/// Ties a shown code to one user and one thing to delete for a short while, without storing it.
/// </summary>
public sealed class DeletionCodes(IDataProtectionProvider protection)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _protector =
        protection.CreateProtector("SignMy2257.Deletion").ToTimeLimitedDataProtector();

    public DeletionChallenge Issue(Guid userId, Guid targetId)
    {
        var code = DeletionCode.Create();
        return new(code, _protector.Protect(Prefix(userId, targetId) + code, Lifetime));
    }

    /// <summary>The challenge a ticket holds, or null when it has expired or is for another user or target.</summary>
    public DeletionChallenge? Read(string? ticket, Guid userId, Guid targetId)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return null;
        }

        try
        {
            var value = _protector.Unprotect(ticket);
            var prefix = Prefix(userId, targetId);
            return value.StartsWith(prefix, StringComparison.Ordinal) ? new(value[prefix.Length..], ticket) : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private static string Prefix(Guid userId, Guid targetId) => $"{userId:N}:{targetId:N}:";
}

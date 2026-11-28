using System.Buffers.Text;
using System.Text;
using Microsoft.Extensions.Options;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Web.Security;

/// <summary>Account emails, free to everyone (REQ-AUTH-7). Links use the configured public address.</summary>
public sealed class AccountEmails(Outbox outbox, AppDbContext db, AuditLog audit, IOptions<SignMyOptions> options)
{
    public Task ConfirmAsync(AppUser user, string token) => SendAsync(
        user, "account-confirm", "Confirm your SignMy2257 account",
        $"Confirm your email address:\n{Link($"account/confirm?user={user.Id}&code={Encode(token)}")}");

    public Task ResetAsync(AppUser user, string token) => SendAsync(
        user, "account-reset", "Reset your SignMy2257 password",
        $"Set a new password:\n{Link($"account/reset-password?user={user.Id}&code={Encode(token)}")}\n\nIf you did not ask for this, ignore this message.");

    public Task AlreadyRegisteredAsync(AppUser user) => SendAsync(
        user, "account-exists", "You already have a SignMy2257 account",
        $"Someone tried to register this address. To sign in or reset your password, open:\n{Link("account/login")}");

    /// <summary>Records a security change and tells the account holder.</summary>
    public async Task SecurityChangeAsync(AppUser user, string action, string description)
    {
        audit.Add(user.Id, action, nameof(AppUser), user.Id);
        await SendAsync(user, "security-notice", "Your SignMy2257 account changed",
            $"{description}\n\nIf this was not you, reset your password:\n{Link("account/forgot-password")}");
    }

    /// <summary>Tells the former account holder. The address is passed on its own: the account is gone.</summary>
    public async Task DeletedAsync(string address)
    {
        outbox.Add("account-deleted", new EmailMessage(address, "Your SignMy2257 account was deleted",
            "Your account, profile, and saved photos were deleted. Records you submitted stay with their producers.\n\n"
            + "If this was not you, contact the operator of the service."));
        await db.SaveChangesAsync();
    }

    public static string Encode(string token) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));

    /// <summary>Returns null for a code that is not valid Base64.</summary>
    public static string? Decode(string? code) =>
        code is not null && Base64Url.IsValid(code) ? Encoding.UTF8.GetString(Base64Url.DecodeFromChars(code)) : null;

    private string Link(string path) => $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/{path}";

    private async Task SendAsync(AppUser user, string kind, string subject, string body)
    {
        outbox.Add(kind, new EmailMessage(user.Email ?? string.Empty, subject, body));
        await db.SaveChangesAsync();
    }
}

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Email;

/// <summary>
/// Addresses that refused optional messages (REQ-MSG-7). Only a keyed hash of each is stored. An opt-out
/// link carries that hash and a tag over it, so the link names an address without containing it, and nobody
/// else can make one.
/// </summary>
public sealed class SuppressionService(AppDbContext db, EnvelopeCipher cipher, AuditLog audit, TimeProvider time)
{
    private const int HashSize = 32;
    private const int TagSize = 16;

    public string Token(string address)
    {
        var hash = Hash(address);
        return Base64Url.EncodeToString([.. hash, .. Tag(hash)]);
    }

    /// <summary>The keyed hash that stands for an address wherever the address itself is not kept.</summary>
    public string AddressKey(string address) => Convert.ToHexStringLower(Hash(address));

    public bool IsValidToken(string token) => Read(token) is not null;

    public Task<bool> IsBlockedAsync(string address, CancellationToken cancellationToken)
    {
        var stored = AddressKey(address);
        return db.Suppressions.AnyAsync(s => s.AddressHash == stored, cancellationToken);
    }

    /// <summary>Blocks the address an opt-out link was made for. Returns false for a link that is not ours.</summary>
    public async Task<bool> BlockAsync(string token, CancellationToken cancellationToken)
    {
        if (Read(token) is not { } hash)
        {
            return false;
        }

        var stored = Convert.ToHexStringLower(hash);
        if (await db.Suppressions.AnyAsync(s => s.AddressHash == stored, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        db.Suppressions.Add(new Suppression
        {
            Id = Guid.NewGuid(),
            AddressHash = stored,
            CreatedUtc = time.GetUtcNow().UtcDateTime,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            // The same link was confirmed twice at once; the address is blocked either way.
            db.ChangeTracker.Clear();
        }

        return true;
    }

    /// <summary>Removes a block at the person's request. Returns false if the address was not blocked.</summary>
    public async Task<bool> RemoveAsync(Guid adminId, string address, CancellationToken cancellationToken)
    {
        var stored = AddressKey(address);
        var row = await db.Suppressions.SingleOrDefaultAsync(s => s.AddressHash == stored, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return false;
        }

        db.Suppressions.Remove(row);
        audit.Add(adminId, "suppression.removed", nameof(Suppression), row.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private byte[] Hash(string address) =>
        cipher.KeyedHash(Encoding.UTF8.GetBytes(MessagePolicy.NormalizeAddress(address)), "suppression-address");

    private byte[] Tag(byte[] hash) => cipher.KeyedHash(hash, "opt-out-link")[..TagSize];

    private byte[]? Read(string token)
    {
        if (!Base64Url.IsValid(token, out var length) || length != HashSize + TagSize)
        {
            return null;
        }

        var bytes = Base64Url.DecodeFromChars(token);
        var hash = bytes[..HashSize];
        return CryptographicOperations.FixedTimeEquals(Tag(hash), bytes.AsSpan(HashSize)) ? hash : null;
    }
}

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Infrastructure.Email;

/// <param name="Time">When the combined email goes out, as HH:mm in the zone.</param>
public sealed record DigestSetting(bool Combined, string Time, string TimeZone);

/// <summary>An account's choice of separate performer emails or one a day (REQ-MSG-11).</summary>
public sealed class DigestService(AppDbContext db, AuditLog audit, TimeProvider time)
{
    public const string TimeField = "Time";
    public const string ZoneField = "TimeZone";
    public const string DefaultTime = "09:00";
    public const string DefaultZone = "UTC";

    /// <summary>The time zones that can be chosen, UTC first.</summary>
    public static IReadOnlyList<string> Zones() => TimeZoneInfo.GetSystemTimeZones()
        .Select(z => z.Id).Where(id => id != DefaultZone).Order(StringComparer.Ordinal)
        .Prepend(DefaultZone).ToList();

    public async Task<DigestSetting> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, cancellationToken)
            .ConfigureAwait(false);
        return new(
            user.DigestMinutes is not null,
            user.DigestMinutes is { } minutes ? Format(minutes) : DefaultTime,
            user.DigestTimeZone ?? DefaultZone);
    }

    /// <summary>
    /// Saves the choice. Messages already waiting are released, so that the new choice applies to them.
    /// </summary>
    public async Task<Result> SetAsync(
        Guid userId, bool combined, string? at, string? zone, CancellationToken cancellationToken)
    {
        int? minutes = null;
        if (combined)
        {
            if (!DigestSchedule.TryParseTime(at, out var parsed))
            {
                return Result.Invalid(TimeField, "Enter a time as hours and minutes, such as 09:30.");
            }

            if (string.IsNullOrEmpty(zone) || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            {
                return Result.Invalid(ZoneField, "Choose a time zone.");
            }

            minutes = (parsed.Hour * 60) + parsed.Minute;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var user = await db.Users.SingleAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false);
        var chosenZone = combined ? zone : null;
        if (user.DigestMinutes == minutes && user.DigestTimeZone == chosenZone)
        {
            return Result.Ok(userId);
        }

        user.DigestMinutes = minutes;
        user.DigestTimeZone = chosenZone;
        audit.Add(userId, "account.email-delivery-changed", nameof(AppUser), userId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;
        await db.Outbox
            .Where(m => m.DigestUserId == userId && m.SentUtc == null && m.FailedUtc == null && m.WithheldUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.DigestUserId, (Guid?)null)
                .SetProperty(m => m.NextAttemptUtc, now), cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(userId);
    }

    /// <summary>
    /// The account that gets combined email at this address, and when its next one is due. Only a confirmed
    /// address counts, so nobody can delay mail to an address that is not theirs.
    /// </summary>
    internal async Task<(Guid UserId, DateTime NextUtc)?> ForAddressAsync(
        string address, CancellationToken cancellationToken)
    {
        var normalized = address.Normalize().ToUpperInvariant();
        var user = await db.Users.AsNoTracking()
            .Where(u => u.NormalizedEmail == normalized && u.EmailConfirmed && u.DigestMinutes != null)
            .Select(u => new { u.Id, u.DigestMinutes, u.DigestTimeZone })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        // A zone the system no longer knows is read as UTC, so that mail still goes out.
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(user.DigestTimeZone ?? DefaultZone, out var found)
            ? found
            : TimeZoneInfo.Utc;
        // The query returns accounts with a time only.
        var at = TimeOnly.MinValue.AddMinutes(user.DigestMinutes!.Value);
        return (user.Id, DigestSchedule.NextUtc(time.GetUtcNow().UtcDateTime, at, zone));
    }

    private static string Format(int minutes) =>
        TimeOnly.MinValue.AddMinutes(minutes).ToString("HH:mm", CultureInfo.InvariantCulture);
}

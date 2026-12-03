using SignMy2257.Infrastructure.Notifications;

namespace SignMy2257.Infrastructure.Persistence;

/// <summary>
/// Adds audit entries, holding identifiers only, to the caller's unit of work. A few actions also raise an instant
/// notice for the administrators, sent once the entry is saved and never holding personal data.
/// </summary>
public sealed class AuditLog
{
    /// <summary>The actions that notify administrators, and the notice for each.</summary>
    public static readonly IReadOnlyDictionary<string, string> Notices = new Dictionary<string, string>
    {
        ["company.created"] = "A producer company was created.",
        ["company.closed"] = "A producer company was closed.",
        ["company.payment-revoked"] = "A company's paid status was revoked.",
        ["account.deleted"] = "An account was deleted.",
    };

    private readonly AppDbContext _db;
    private readonly TimeProvider _time;
    private readonly IAdminNotifier _notifier;
    private readonly List<string> _pending = [];

    public AuditLog(AppDbContext db, TimeProvider time, IAdminNotifier notifier)
    {
        _db = db;
        _time = time;
        _notifier = notifier;
        _db.SavedChanges += (_, _) => Flush();
    }

    public void Add(Guid? actorUserId, string action, string targetType, Guid targetId)
    {
        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorUserId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Utc = _time.GetUtcNow().UtcDateTime,
        });
        if (Notices.ContainsKey(action))
        {
            _pending.Add(action);
        }
    }

    private void Flush()
    {
        foreach (var action in _pending)
        {
            _notifier.Notify("SignMy2257", Notices[action]);
        }

        _pending.Clear();
    }
}

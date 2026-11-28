namespace SignMy2257.Infrastructure.Persistence;

/// <summary>Adds audit entries, holding identifiers only, to the caller's unit of work.</summary>
public sealed class AuditLog(AppDbContext db, TimeProvider time)
{
    public void Add(Guid? actorUserId, string action, string targetType, Guid targetId) =>
        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorUserId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Utc = time.GetUtcNow().UtcDateTime,
        });
}

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SignMy2257.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<ProducerOrg> ProducerOrgs => Set<ProducerOrg>();
    public DbSet<OrgMember> OrgMembers => Set<OrgMember>();
    public DbSet<PlanLimit> PlanLimits => Set<PlanLimit>();
    public DbSet<OrgLimitOverride> OrgLimitOverrides => Set<OrgLimitOverride>();
    public DbSet<Entitlement> Entitlements => Set<Entitlement>();
    public DbSet<OrgInvitation> OrgInvitations => Set<OrgInvitation>();
    public DbSet<Production> Productions => Set<Production>();
    public DbSet<ProductionUrl> ProductionUrls => Set<ProductionUrl>();
    public DbSet<ProductionProducer> ProductionProducers => Set<ProductionProducer>();
    public DbSet<CoProducerInvitation> CoProducerInvitations => Set<CoProducerInvitation>();
    public DbSet<Participation> Participations => Set<Participation>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<StagedImage> StagedImages => Set<StagedImage>();
    public DbSet<StagedDetails> StagedDetails => Set<StagedDetails>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<GeneratedPdf> GeneratedPdfs => Set<GeneratedPdf>();
    public DbSet<SavedImage> SavedImages => Set<SavedImage>();
    public DbSet<PerformerProfile> PerformerProfiles => Set<PerformerProfile>();
    public DbSet<ProfileEntry> ProfileEntries => Set<ProfileEntry>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<Suppression> Suppressions => Set<Suppression>();
    public DbSet<EmailRefusal> EmailRefusals => Set<EmailRefusal>();
    public DbSet<DeletionWarning> DeletionWarnings => Set<DeletionWarning>();
    public DbSet<CompanyClosure> CompanyClosures => Set<CompanyClosure>();

    /// <summary>True while the company is marked for closure.</summary>
    public Task<bool> IsClosingAsync(Guid orgId, CancellationToken cancellationToken) =>
        CompanyClosures.AnyAsync(c => c.OrgId == orgId, cancellationToken);

    /// <summary>True while the production's primary producer is marked for closure.</summary>
    public Task<bool> IsProductionClosingAsync(Guid productionId, CancellationToken cancellationToken) =>
        ProductionProducers.AnyAsync(
            p => p.ProductionId == productionId && p.Role == ProducerRole.Primary
                && CompanyClosures.Any(c => c.OrgId == p.OrgId),
            cancellationToken);

    public Task<bool> IsSuspendedAsync(Guid orgId, CancellationToken cancellationToken) =>
        ProducerOrgs.AnyAsync(o => o.Id == orgId && o.SuspendedUtc != null, cancellationToken);

    /// <summary>True while the production's primary producer is suspended.</summary>
    public Task<bool> IsProductionSuspendedAsync(Guid productionId, CancellationToken cancellationToken) =>
        ProductionProducers.AnyAsync(
            p => p.ProductionId == productionId && p.Role == ProducerRole.Primary
                && ProducerOrgs.Any(o => o.Id == p.OrgId && o.SuspendedUtc != null),
            cancellationToken);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<OrgMember>(member =>
        {
            member.HasKey(m => new { m.OrgId, m.UserId });
            member.HasOne<ProducerOrg>().WithMany().HasForeignKey(m => m.OrgId).OnDelete(DeleteBehavior.Cascade);
            member.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<OrgInvitation>(invitation =>
        {
            invitation.HasIndex(i => i.TokenHash).IsUnique();
            invitation.HasOne<ProducerOrg>().WithMany().HasForeignKey(i => i.OrgId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<CoProducerInvitation>(invitation =>
        {
            invitation.HasIndex(i => i.TokenHash).IsUnique();
            invitation.HasIndex(i => i.NormalizedEmail);
            invitation.HasOne<Production>().WithMany().HasForeignKey(i => i.ProductionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<ProductionUrl>(url =>
        {
            url.HasKey(u => new { u.ProductionId, u.Position });
            url.HasOne<Production>().WithMany().HasForeignKey(u => u.ProductionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<ProductionProducer>(producer =>
        {
            producer.HasKey(p => new { p.ProductionId, p.OrgId });
            producer.HasIndex(p => p.OrgId);
            // A production has exactly one primary producer (REQ-PROD-2).
            producer.HasIndex(p => p.ProductionId).IsUnique().HasFilter($"\"Role\" = {(int)ProducerRole.Primary}");
            producer.HasOne<Production>().WithMany().HasForeignKey(p => p.ProductionId).OnDelete(DeleteBehavior.Cascade);
            // Removing a company must first deal with its productions.
            producer.HasOne<ProducerOrg>().WithMany().HasForeignKey(p => p.OrgId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<Participation>(participation =>
        {
            participation.HasIndex(p => p.ProductionId);
            participation.HasOne<Production>().WithMany().HasForeignKey(p => p.ProductionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<Invitation>(invitation =>
        {
            invitation.HasIndex(i => i.TokenHash).IsUnique();
            invitation.HasIndex(i => i.ParticipationId);
            invitation.HasOne<Participation>().WithMany().HasForeignKey(i => i.ParticipationId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<StagedImage>(image =>
        {
            image.HasIndex(x => new { x.ParticipationId, x.Kind }).IsUnique();
            image.HasOne<Participation>().WithMany().HasForeignKey(x => x.ParticipationId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<StagedDetails>(details =>
        {
            details.HasKey(d => d.ParticipationId);
            details.HasOne<Participation>().WithOne().HasForeignKey<StagedDetails>(d => d.ParticipationId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<Submission>(submission =>
        {
            submission.HasIndex(s => new { s.ParticipationId, s.Version }).IsUnique();
            submission.HasOne<Participation>().WithMany().HasForeignKey(s => s.ParticipationId).OnDelete(DeleteBehavior.Cascade);
            submission.HasIndex(s => s.PerformerUserId);
            // The producer keeps the record when the performer's account goes (REQ-DATA-8).
            submission.HasOne<AppUser>().WithMany().HasForeignKey(s => s.PerformerUserId).OnDelete(DeleteBehavior.SetNull);
        });
        builder.Entity<Document>(document =>
        {
            document.HasIndex(d => new { d.SubmissionId, d.Kind }).IsUnique();
            document.HasOne<Submission>().WithMany().HasForeignKey(d => d.SubmissionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<GeneratedPdf>(pdf =>
        {
            pdf.HasIndex(p => p.SubmissionId).IsUnique();
            pdf.HasOne<Submission>().WithMany().HasForeignKey(p => p.SubmissionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<SavedImage>(image =>
        {
            image.HasIndex(x => new { x.UserId, x.Kind }).IsUnique();
            image.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<PerformerProfile>(profile =>
        {
            profile.HasKey(p => p.UserId);
            profile.HasOne<AppUser>().WithOne().HasForeignKey<PerformerProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<ProfileEntry>(entry =>
        {
            entry.HasIndex(e => e.UserId);
            entry.HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<CompanyClosure>().HasKey(c => c.OrgId);
        builder.Entity<PlanLimit>().HasKey(l => new { l.Tier, l.Kind });
        builder.Entity<OrgLimitOverride>(limit =>
        {
            limit.HasKey(l => new { l.OrgId, l.Kind });
            limit.HasOne<ProducerOrg>().WithMany().HasForeignKey(l => l.OrgId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<Entitlement>(entry =>
        {
            entry.HasIndex(e => e.OrgId);
            entry.HasOne<ProducerOrg>().WithMany().HasForeignKey(e => e.OrgId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<OutboxMessage>().HasIndex(m => m.NextAttemptUtc);
        builder.Entity<OutboxMessage>().HasIndex(m => new { m.OrgId, m.CreatedUtc });
        builder.Entity<OutboxMessage>().HasIndex(m => m.RecipientHash);
        builder.Entity<EmailRefusal>().HasIndex(r => r.Utc);
        builder.Entity<Suppression>().HasIndex(s => s.AddressHash).IsUnique();
        builder.Entity<DeletionWarning>(warning =>
        {
            warning.HasIndex(w => new { w.ProductionId, w.UserId, w.Kind }).IsUnique();
            warning.HasOne<Production>().WithMany().HasForeignKey(w => w.ProductionId).OnDelete(DeleteBehavior.Cascade);
            warning.HasOne<AppUser>().WithMany().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    // SQLite stores no time zone; every stored time is UTC.
    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        value => value.ToUniversalTime(),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

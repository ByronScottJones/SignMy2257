namespace SignMy2257.Core;

public enum DocumentKind
{
    IdFront = 1,
    IdBack = 2,
    Face = 3,
    Signature = 4,
}

/// <summary>Everything shown at signing, kept unchanged for the record (REQ-PERF-5).</summary>
public sealed record SubmissionSnapshot
{
    /// <summary>The primary producer first, then co-producers.</summary>
    public IReadOnlyList<CompanyDetails> Producers { get; init; } = [];

    public ProductionDetails Production { get; init; } = new();
    public PerformerDetails Performer { get; init; } = new();
    public string StatementVersion { get; init; } = "";
    public IReadOnlyList<string> DataHandling { get; init; } = [];
    public IReadOnlyList<string> Attestation { get; init; } = [];
    public DateTime SignedUtc { get; init; }

    /// <summary>Text the performer added before signing, or empty.</summary>
    public string Addendum { get; init; } = "";

    public string LegalName => string.Join(' ',
        new[] { Performer.FirstName, Performer.MiddleName, Performer.LastName }.Where(part => part.Length > 0));
}

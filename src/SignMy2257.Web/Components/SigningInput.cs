namespace SignMy2257.Web.Components;

/// <summary>What the review and signing form sends.</summary>
public sealed class SigningInput
{
    public string? Addendum { get; set; }
    public bool AcceptDataHandling { get; set; }
    public bool Attest { get; set; }

    /// <summary>The drawing as a PNG data URL, filled in by the signature box.</summary>
    public string? Signature { get; set; }

    /// <summary>Identifies what the page showed, so that a change is noticed before signing counts.</summary>
    public string? Reviewed { get; set; }

    /// <summary>Keep the details in the signed-in performer's account.</summary>
    public bool SaveDetails { get; set; }

    /// <summary>Set by the buttons that go back to change the details or photos.</summary>
    public string? GoTo { get; set; }

    public byte[]? SignatureImage()
    {
        const string prefix = "data:image/png;base64,";
        if (Signature?.StartsWith(prefix, StringComparison.Ordinal) != true)
        {
            return null;
        }

        var encoded = Signature.AsSpan(prefix.Length);
        var buffer = new byte[encoded.Length / 4 * 3 + 3];
        return Convert.TryFromBase64Chars(encoded, buffer, out var length) ? buffer[..length] : null;
    }
}

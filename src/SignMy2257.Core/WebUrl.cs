namespace SignMy2257.Core;

public static class WebUrl
{
    /// <summary>An absolute http or https address of at most 2,000 characters.</summary>
    public static bool IsValid(string value)
    {
        var errors = new List<ValidationError>();
        TextRules.Check(errors, "Url", "URL", value, 1, 2000);
        return errors.Count == 0
            && Uri.TryCreate(value, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
    }
}

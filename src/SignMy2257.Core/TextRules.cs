using System.Text;

namespace SignMy2257.Core;

/// <summary>A validation failure tied to the form field that caused it.</summary>
public sealed record ValidationError(string Field, string Message);

/// <summary>The normalization and length rules that apply to every text field.</summary>
public static class TextRules
{
    /// <summary>Trims and normalizes to Unicode NFC. Null becomes empty.</summary>
    public static string Normalize(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        // Normalize throws on unpaired surrogates; leave those for Check to reject.
        return HasInvalidCharacters(trimmed) ? trimmed : trimmed.Normalize(NormalizationForm.FormC);
    }

    /// <summary>Checks a normalized value; a minimum of zero makes the field optional.</summary>
    public static void Check(ICollection<ValidationError> errors, string field, string label, string value, int min, int max)
    {
        if (HasInvalidCharacters(value))
        {
            errors.Add(new(field, $"{label} contains characters that are not allowed."));
            return;
        }

        var length = value.EnumerateRunes().Count();
        if (min > 0 && length == 0)
        {
            errors.Add(new(field, $"{label} is required."));
        }
        else if (length < min || length > max)
        {
            errors.Add(new(field, $"{label} must be {min} to {max} characters."));
        }
    }

    private static bool HasInvalidCharacters(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i]))
            {
                return true;
            }

            if (char.IsSurrogate(value[i]))
            {
                if (i + 1 >= value.Length || !char.IsSurrogatePair(value[i], value[i + 1]))
                {
                    return true;
                }

                i++;
            }
        }

        return false;
    }
}

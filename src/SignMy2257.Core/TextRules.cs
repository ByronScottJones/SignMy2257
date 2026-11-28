using System.Globalization;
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

    /// <summary>Normalizes text that may hold several lines: line endings become "\n" and tabs become spaces.</summary>
    public static string NormalizeBlock(string? value) =>
        string.Join('\n', (value ?? string.Empty).ReplaceLineEndings("\n").Replace('\t', ' ')
            .Split('\n').Select(Normalize)).Trim('\n');

    /// <summary>Checks normalized text of several lines, which may be empty. Line breaks count as characters.</summary>
    public static void CheckBlock(ICollection<ValidationError> errors, string field, string label, string value, int max)
    {
        if (value.Split('\n').Any(HasInvalidCharacters))
        {
            errors.Add(new(field, $"{label} contains characters that are not allowed."));
        }
        else if (value.EnumerateRunes().Count() > max)
        {
            errors.Add(new(field, string.Create(CultureInfo.InvariantCulture, $"{label} must be at most {max:N0} characters.")));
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

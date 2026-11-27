using System.Globalization;
using SignMy2257.Core;

namespace SignMy2257.Web.Components;

/// <summary>The mutable shape that the production form binds to.</summary>
public static class ProductionForm
{
    private const string DateFormat = "yyyy-MM-dd";

    public sealed class Input
    {
        public string? Title { get; set; }
        public string? Identifier { get; set; }
        public string? OriginalDate { get; set; }
        public string? Location { get; set; }

        /// <summary>One URL per line.</summary>
        public string? Urls { get; set; }

        public ProductionDetails ToDetails() => new()
        {
            Title = Title ?? "",
            Identifier = Identifier ?? "",
            // Anything but yyyy-MM-dd is left empty and reported by validation.
            OriginalDate = DateOnly.TryParseExact(OriginalDate, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null,
            Location = Location ?? "",
            Urls = (Urls ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        };

        public static Input From(ProductionDetails details) => new()
        {
            Title = details.Title,
            Identifier = details.Identifier,
            OriginalDate = details.OriginalDate?.ToString(DateFormat, CultureInfo.InvariantCulture),
            Location = details.Location,
            Urls = string.Join('\n', details.Urls),
        };
    }
}

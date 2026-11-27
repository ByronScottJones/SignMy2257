namespace SignMy2257.Core;

/// <summary>A point as fractions of an image's width and height, from its top left.</summary>
public readonly record struct Corner(double X, double Y);

/// <summary>A performer's adjustments to an uploaded image.</summary>
public sealed record ImageEdit
{
    public const int MaxAdjustment = 50;

    private static readonly Corner[] Whole = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];

    /// <summary>Percent change, negative for darker.</summary>
    public int Brightness { get; init; }

    /// <summary>Percent change, negative for flatter.</summary>
    public int Contrast { get; init; }

    /// <summary>The area to keep: its top left, top right, bottom right, and bottom left corners.</summary>
    public IReadOnlyList<Corner> Corners { get; init; } = Whole;

    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        if (Math.Abs(Brightness) > MaxAdjustment || Math.Abs(Contrast) > MaxAdjustment)
        {
            errors.Add(new(nameof(Brightness), $"Brightness and contrast must be from -{MaxAdjustment} to {MaxAdjustment}."));
        }

        if (Corners.Count != 4 || Corners.Any(c => c.X is not (>= 0 and <= 1) || c.Y is not (>= 0 and <= 1)))
        {
            errors.Add(new(nameof(Corners), "Every corner must be inside the image."));
        }
        else if (!IsClockwise())
        {
            // The order lets a sideways card be turned upright, without ever mirroring it.
            errors.Add(new(nameof(Corners),
                "Place the corners in order around the area, clockwise from its top left, without crossing."));
        }

        return errors;
    }

    private bool IsClockwise() => Enumerable.Range(0, 4).All(i =>
    {
        Corner a = Corners[i], b = Corners[(i + 1) % 4], c = Corners[(i + 2) % 4];
        return ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X)) > 1e-9;
    });
}

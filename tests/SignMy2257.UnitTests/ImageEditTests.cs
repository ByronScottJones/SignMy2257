using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class ImageEditTests
{
    [Fact]
    public void Validate_NoChange_Passes() => new ImageEdit().Validate().Should().BeEmpty();

    [Theory]
    // A tilted but convex card.
    [InlineData(new[] { 0.2, 0.1, 0.9, 0.3, 0.8, 0.9, 0.1, 0.7 }, true)]
    // Starting at another corner keeps the clockwise order.
    [InlineData(new[] { 1.0, 0, 1, 1, 0, 1, 0, 0 }, true)]
    // Mirrored order.
    [InlineData(new[] { 0.0, 0, 0, 1, 1, 1, 1, 0 }, false)]
    // Crossed sides.
    [InlineData(new[] { 0.0, 0, 1, 1, 1, 0, 0, 1 }, false)]
    // No area.
    [InlineData(new[] { 0.0, 0, 0.5, 0, 1, 0, 0.5, 0 }, false)]
    [InlineData(new[] { -0.1, 0, 1, 0, 1, 1, 0, 1 }, false)]
    [InlineData(new[] { double.NaN, 0, 1, 0, 1, 1, 0, 1 }, false)]
    public void Validate_Corners_MustBeInsideAndClockwise(double[] v, bool accepted)
    {
        var edit = new ImageEdit { Corners = [new(v[0], v[1]), new(v[2], v[3]), new(v[4], v[5]), new(v[6], v[7])] };

        edit.Validate().Any().Should().Be(!accepted);
    }

    [Theory]
    [InlineData(50, -50, true)]
    [InlineData(51, 0, false)]
    [InlineData(0, -51, false)]
    public void Validate_Adjustments_HaveLimits(int brightness, int contrast, bool accepted) =>
        new ImageEdit { Brightness = brightness, Contrast = contrast }.Validate().Any().Should().Be(!accepted);
}

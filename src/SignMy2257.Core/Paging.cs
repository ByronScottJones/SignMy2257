namespace SignMy2257.Core;

/// <summary>One page of a list, numbered from 1.</summary>
public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int Pages, int Total);

public static class Paging
{
    public const int Size = 25;

    /// <summary>The requested page of the items; a page outside the list becomes the nearest one.</summary>
    public static Paged<T> Of<T>(IReadOnlyList<T> items, int? requested)
    {
        var pages = Math.Max(1, (items.Count + Size - 1) / Size);
        var page = Math.Clamp(requested ?? 1, 1, pages);
        return new Paged<T>(items.Skip((page - 1) * Size).Take(Size).ToList(), page, pages, items.Count);
    }
}

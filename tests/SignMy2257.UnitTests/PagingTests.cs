using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class PagingTests
{
    [Theory]
    [InlineData(0, null, 1, 1, 0)]
    [InlineData(25, null, 1, 1, 25)]
    [InlineData(26, 2, 2, 2, 1)]
    [InlineData(26, 9, 2, 2, 1)]
    [InlineData(26, -4, 1, 2, 25)]
    public void Of_RequestedPage_StaysWithinTheList(int count, int? requested, int page, int pages, int shown)
    {
        var result = Paging.Of(Enumerable.Range(1, count).ToList(), requested);

        result.Page.Should().Be(page);
        result.Pages.Should().Be(pages);
        result.Items.Should().HaveCount(shown);
        result.Total.Should().Be(count);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests.Screens;

public sealed class PageStateTests
{
    [Theory]
    // One page, and seven: every number.
    [InlineData(1, 1, "1")]
    [InlineData(1, 7, "1 2 3 4 5 6 7")]
    [InlineData(4, 7, "1 2 3 4 5 6 7")]
    [InlineData(7, 7, "1 2 3 4 5 6 7")]
    // Eight and 103 pages: never more than seven items, 0 is the gap.
    [InlineData(1, 8, "1 2 3 4 5 0 8")]
    [InlineData(4, 8, "1 2 3 4 5 0 8")]
    [InlineData(5, 8, "1 0 4 5 6 7 8")]
    [InlineData(8, 8, "1 0 4 5 6 7 8")]
    [InlineData(1, 103, "1 2 3 4 5 0 103")]
    [InlineData(51, 103, "1 0 50 51 52 0 103")]
    [InlineData(99, 103, "1 0 98 99 100 0 103")]
    [InlineData(100, 103, "1 0 99 100 101 102 103")]
    [InlineData(103, 103, "1 0 99 100 101 102 103")]
    public void Items_KeepTheFirstAndLastPage_InAtMostSeven(int page, int pages, string expected)
        => Assert.Equal(expected, string.Join(' ', PageItems.Of(page, pages)));

    [Theory]
    [InlineData(100, 2)]
    [InlineData(20, 6)]
    public void ANewSize_KeepsTheFirstRowShown(int size, int expected)
    {
        // Page 3 of 50 starts at row 101.
        PageState state = new();
        state.Turn(3);

        state.Resize(size);

        Assert.Equal((size, expected), (state.Size, state.Page));
    }

    [Theory]
    [InlineData("units", "units?page=3")]
    [InlineData("units?kind=1&size=100", "units?kind=1&page=3")]
    [InlineData("units?page=9#top", "units?page=3")]
    public void Write_KeepsTheRestOfTheAddress_AndLeavesDefaultsOut(string address, string expected)
    {
        PageState state = new();
        state.Turn(3);

        Assert.Equal(expected, state.Write(address));
    }

    [Fact]
    public void WhileTheQuestionHoldsFreeText_NoPageGoesIntoTheAddress_AndTheOneShownStays()
    {
        PageState state = new();
        state.Resize(20);
        state.Turn(4);

        Assert.Equal("units?size=20", state.Write("units?page=2", freeText: true));
        state.Read("units?size=20", freeText: true);
        Assert.Equal(4, state.Page);
        state.Read("units?size=20");
        Assert.Equal(1, state.Page);
    }

    [Theory]
    [InlineData("units?page=99999", 50, 200)]
    [InlineData("units?page=99999999999999999999", 50, 200)]
    [InlineData("units?page=150&size=100", 100, 100)]
    [InlineData("units?page=-3&size=7", 50, 1)]
    [InlineData("units?page=abc", 50, 1)]
    public void AnAddress_IsBroughtWithinWhatCanBeAsked_BeforeAnybodyIsAsked(string address, int size, int page)
    {
        PageState state = new();

        state.Read(address);

        Assert.Equal((size, page), (state.Size, state.Page));
    }

    [Fact]
    public void Order_IsReadAndWritten_AndLeadsToPageOne()
    {
        PageState state = new("name", false, "name", "seen");
        state.Read("people?dir=desc&page=4&sort=seen");
        Assert.Equal(("seen", true, 4), (state.Order, state.Descending, state.Page));
        Assert.Equal("people?sort=seen&dir=desc&page=4", state.Write("people"));

        state.OrderBy("name", false);

        Assert.Equal("people", state.Write("people?sort=seen&dir=desc&page=4"));
        state.Read("people?sort=salary&dir=up");
        Assert.Equal(("name", false), (state.Order, state.Descending));
        // A list without orders of its own leaves those words of the address to whoever writes them.
        Assert.Equal("customers?dir=asc&page=2", new PageState().Write("customers?dir=asc", page: 2));
    }

    [Fact]
    public void APagePastTheEnd_GoesToTheLast_ThenToPageOne_ThenNoMore()
    {
        PageState state = new();
        state.Turn(9);

        Assert.True(state.Correct(rows: 0, total: 300));
        Assert.Equal(6, state.Page);
        // The correction replaces the address, and reading it back is not a new question.
        state.Read("people?page=6");
        Assert.True(state.Correct(rows: 0, total: 300));
        Assert.Equal(1, state.Page);
        Assert.False(state.Correct(rows: 0, total: 300));
        Assert.Equal(1, state.Page);
    }

    [Fact]
    public void AnEmptyList_OrAPageWithRows_IsNotCorrected()
    {
        PageState state = new();
        state.Turn(3);

        Assert.False(state.Correct(rows: 0, total: 0));
        Assert.False(state.Correct(rows: 1, total: 101));
        Assert.Equal(3, state.Page);
    }

    [Theory]
    [InlineData(101, 3)]
    [InlineData(100, 2)]
    [InlineData(0, 1)]
    public void AListHeldWhole_ShowsItsLastPageWithRows(int total, int expected)
    {
        PageState state = new();
        state.Turn(3);

        Assert.Equal(expected, state.Fit(total));
    }
}

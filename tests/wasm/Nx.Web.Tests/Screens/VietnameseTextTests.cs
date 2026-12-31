// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Web.ViewModels.Text;
using Xunit;

namespace Nx.Web.Tests.Screens;

public sealed class VietnameseTextTests
{
    private static bool Reference(string? haystack, string? query)
    {
        string foldedQuery = VietnameseText.Fold(query).Trim();
        return foldedQuery.Length == 0 || VietnameseText.Fold(haystack).Contains(foldedQuery, System.StringComparison.Ordinal);
    }

    [Fact]
    public void FoldQuery_FoldsAndTrims()
    {
        Assert.Equal("duc", VietnameseText.FoldQuery("  ĐỨC  "));
        Assert.Equal(string.Empty, VietnameseText.FoldQuery(null));
    }

    [Theory]
    [InlineData("Nguyễn Đức Thắng", "nguyen duc")]
    [InlineData("Nguyễn Đức Thắng", "NGUYEN ĐỨC")]
    [InlineData("Nguyễn Đức Thắng", "xyz")]
    [InlineData("Nguyễn Đức Thắng", "")]
    [InlineData("Nguyễn Đức Thắng", "   ")]
    [InlineData("Nguyễn Đức Thắng", null)]
    [InlineData("", "a")]
    [InlineData("", "")]
    [InlineData(null, "a")]
    [InlineData(null, null)]
    [InlineData("an@acme.vn", "AN@ACME")]
    public void ContainsPrefolded_MatchesReferenceImplementation(string? haystack, string? query)
    {
        bool expected = Reference(haystack, query);

        Assert.Equal(expected, VietnameseText.ContainsPrefolded(VietnameseText.Fold(haystack), VietnameseText.FoldQuery(query)));
    }
}

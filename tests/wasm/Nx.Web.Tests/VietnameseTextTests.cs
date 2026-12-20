// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Web.ViewModels.Text;
using Xunit;

namespace Nx.Web.Tests;

public sealed class VietnameseTextTests
{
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
    public void ContainsPrefolded_MatchesContainsFolded(string? haystack, string? query)
    {
        bool expected = VietnameseText.ContainsFolded(haystack, query);

        Assert.Equal(expected, VietnameseText.ContainsPrefolded(VietnameseText.Fold(haystack), VietnameseText.FoldQuery(query)));
    }
}

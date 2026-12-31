// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Text.Search;
using Xunit;

namespace Nx.UI.Tests.Text;

public sealed class SearchSnippetBuilderTests
{
    [Fact]
    public void Build_UnaccentedQuery_MatchesAccentedBodyAndReturnsOriginalText()
    {
        SearchSnippet snippet = SearchSnippetBuilder.Build("Đặng Quốc Việt đã gửi báo cáo", "dang quoc viet");

        Assert.Equal(string.Empty, snippet.Before);
        Assert.Equal("Đặng Quốc Việt", snippet.Match);
        Assert.Equal(" đã gửi báo cáo", snippet.After);
    }

    [Fact]
    public void Build_LongBody_CutsLeftWithEllipsisAndKeepsMatch()
    {
        string body = new string('a', 60) + " báo cáo tuần " + new string('b', 60);

        SearchSnippet snippet = SearchSnippetBuilder.Build(body, "bao cao", 40);

        Assert.Equal("báo cáo", snippet.Match);
        Assert.StartsWith("…", snippet.Before, System.StringComparison.Ordinal);
        Assert.EndsWith("…", snippet.After, System.StringComparison.Ordinal);
        Assert.True(snippet.Before.Length + snippet.Match.Length + snippet.After.Length <= 42);
    }

    [Fact]
    public void Build_NoMatch_ReturnsLeadingTextOnly()
    {
        SearchSnippet snippet = SearchSnippetBuilder.Build("xin chào mọi người trong nhóm", "zzz", 10);

        Assert.Equal(string.Empty, snippet.Before);
        Assert.Equal(string.Empty, snippet.Match);
        Assert.Equal("xin chào m…", snippet.After);
    }

    [Fact]
    public void Build_NullOrEmpty_DoesNotThrow()
    {
        Assert.Equal(default, SearchSnippetBuilder.Build(null, "abc"));
        Assert.Equal(default, SearchSnippetBuilder.Build(string.Empty, "abc"));
        SearchSnippet noQuery = SearchSnippetBuilder.Build("hello", null);
        Assert.Equal("hello", noQuery.After);
        Assert.Equal(string.Empty, noQuery.Match);
    }

    [Fact]
    public void Build_NewlinesCollapsed()
    {
        SearchSnippet snippet = SearchSnippetBuilder.Build("dòng một\n\n  dòng   hai", "dong hai");

        Assert.Equal("dòng một ", snippet.Before);
        Assert.Equal("dòng hai", snippet.Match);
        Assert.Equal(string.Empty, snippet.After);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Text.Search;
using Xunit;

namespace Nx.UI.Tests.Text;

/// <summary><see cref="FoldedQuery"/> must be exactly equivalent to the former per-candidate <c>ContainsFolded</c>.</summary>
public sealed class FoldedQueryTests
{
    public static TheoryData<string?, string?> Matrix()
    {
        string?[] haystacks = [null, string.Empty, "  ", "Nguyễn Văn Đạt", "kỹ-thuật-backend", "Đội kế hoạch"];
        string?[] needles = [null, string.Empty, "  ", "-", "nguyen van", "NGUYỄN", "ky thuat", "doi ke", "zzz"];
        TheoryData<string?, string?> data = [];
        foreach (string? h in haystacks)
        {
            foreach (string? n in needles)
            {
                data.Add(h, n);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Matches_EqualsReferenceContainsFolded(string? haystack, string? needle)
        => Assert.Equal(Reference(haystack, needle), FoldedQuery.Create(needle).Matches(haystack));

    [Fact]
    public void DefaultQuery_MatchesEverything()
        => Assert.True(default(FoldedQuery).Matches("anything"));

    private static bool Reference(string? haystack, string? needle)
    {
        if (string.IsNullOrWhiteSpace(needle))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(haystack))
        {
            return false;
        }

        return VietnameseTextFolder.ContainsPrefolded(haystack, VietnameseTextFolder.Fold(needle));
    }
}

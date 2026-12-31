// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Text;
using Nx.UI.Core.Text.Search;
using Xunit;

namespace Nx.UI.Tests.Text;

public sealed class VietnameseTextFolderTests
{
    [Fact]
    public void ContainsFolded_MatchesVietnameseWithAndWithoutDiacritics()
    {
        Assert.True(VietnameseTextFolder.ContainsFolded("Nguyễn Văn Đạt", "nguyen van dat"));
        Assert.True(VietnameseTextFolder.ContainsFolded("Đặng Thị Minh Anh", "dang"));
        Assert.True(VietnameseTextFolder.ContainsFolded("kỹ-thuật-backend", "ky thuat"));
        Assert.False(VietnameseTextFolder.ContainsFolded("kỹ-thuật-backend", "ke toan"));
    }

    [Fact]
    public void NormalizeForSend_ConvertsNfdToNfcByteExact()
    {
        string expectedNfc = "Tiếng Việt có dấu đầy đủ";
        string decomposedNfd = expectedNfc.Normalize(NormalizationForm.FormD);

        string normalized = VietnameseTextFolder.NormalizeForSend("  " + decomposedNfd + "  ");

        Assert.Equal(expectedNfc, normalized);
        Assert.True(normalized.IsNormalized(NormalizationForm.FormC));
    }

    [Fact]
    public void ExtractInitials_ReturnsExpectedTwoLetterCodes()
    {
        Assert.Equal("MA", VietnameseTextFolder.ExtractInitials("Nguyễn Minh Anh"));
        Assert.Equal("TB", VietnameseTextFolder.ExtractInitials("#kỹ-thuật-backend"));
        Assert.Equal("NX", VietnameseTextFolder.ExtractInitials("   "));
    }

    [Fact]
    public void Fold_AsciiAlreadyFolded_ReturnsSameInstanceWithoutAllocating()
    {
        string folded = "nguyen van a";
        Assert.Same(folded, VietnameseTextFolder.Fold(folded));

        _ = MeasureAllocatedBytes(folded, 200);

        // The runtime can allocate once on this thread at any point. An allocation of the code under test
        // shows up in every measurement, so the smallest one is what the calls themselves allocate.
        long smallest = long.MaxValue;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            smallest = Math.Min(smallest, MeasureAllocatedBytes(folded, 1000));
        }

        Assert.Equal(0L, smallest);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static long MeasureAllocatedBytes(string folded, int iterations)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            _ = VietnameseTextFolder.Fold(folded);
            _ = VietnameseTextFolder.ContainsPrefolded(folded, "van");
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Theory]
    [InlineData("  Hello-World_X ", "hello world x")]
    [InlineData("ABC", "abc")]
    [InlineData("a-b", "a b")]
    [InlineData("x", "x")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("Nguyễn Văn Đạt", "nguyen van dat")]
    [InlineData("kỹ-thuật", "ky thuat")]
    public void Fold_AsciiMixedCaseAndSeparators_MatchesLegacyResult(string? input, string expected) =>
        Assert.Equal(expected, VietnameseTextFolder.Fold(input));

    [Theory]
    [InlineData("Nguyễn Văn Đạt", "van")]
    [InlineData("Nguyễn Văn Đạt", "VĂN ĐẠ")]
    [InlineData("kỹ-thuật-backend", "ke toan")]
    [InlineData("Hello World", "o w")]
    [InlineData("Hello World", "xyz")]
    [InlineData("Hello World", "")]
    [InlineData("Hello World", "  ")]
    [InlineData("", "x")]
    [InlineData(null, "x")]
    [InlineData("abc", "-")]
    public void ContainsPrefolded_EqualsContainsFolded_ForMixedInputs(string? haystack, string needle)
    {
        Assert.Equal(
            VietnameseTextFolder.ContainsFolded(haystack, needle),
            VietnameseTextFolder.ContainsPrefolded(haystack, VietnameseTextFolder.Fold(needle)) || string.IsNullOrWhiteSpace(needle));
    }
}

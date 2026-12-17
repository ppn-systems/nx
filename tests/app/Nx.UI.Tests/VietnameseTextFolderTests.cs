// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text;
using Nx.UI.Core.Text;
using Xunit;

namespace Nx.UI.Tests;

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
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Satellites.Media;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MediaFileNameTests
{
    [Theory]
    [InlineData("photo.exe", "image/png", "photo.png")]
    [InlineData("photo", "image/jpeg", "photo.jpg")]
    [InlineData("a.b.txt", "application/pdf", "a.b.pdf")]
    [InlineData("anim.png", "image/gif", "anim.gif")]
    [InlineData("pic.png", "image/webp", "pic.webp")]
    public void Forced_ReplacesExtensionFromSniffedType(string stored, string sniffed, string expected) =>
        Assert.Equal(expected, MediaFileName.Forced(stored, sniffed));

    [Theory]
    [InlineData("../../etc/passwd.png", "passwd.pdf")]
    [InlineData("..\\..\\win\\passwd.png", "passwd.pdf")]
    [InlineData("C:\\dir\\sub/name.png", "name.pdf")]
    public void Forced_StripsPathSeparatorsOfBothStyles(string stored, string expected) =>
        Assert.Equal(expected, MediaFileName.Forced(stored, "application/pdf"));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData(".png")]
    public void Forced_EmptyStem_BecomesFile(string? stored) =>
        Assert.Equal("file.png", MediaFileName.Forced(stored, "image/png"));

    [Fact]
    public void Forced_LongStem_IsTruncatedTo100() =>
        Assert.Equal(new string('a', 100) + ".pdf", MediaFileName.Forced(new string('a', 300) + ".png", "application/pdf"));

    [Fact]
    public void Forced_AsciiOnly_ReplacesVietnameseLetters()
    {
        Assert.Equal("B_ng_gi_.png", MediaFileName.Forced("Bảng giá.png", "image/png", asciiOnly: true));
        Assert.Equal("file.png", MediaFileName.Forced("ảẹ ơ.jpg", "image/png", asciiOnly: true));
        Assert.Equal("Bảng giá.png", MediaFileName.Forced("Bảng giá.jpg", "image/png"));
    }

    [Fact]
    public void Forced_UnknownType_HasNoExtension() =>
        Assert.Equal("doc", MediaFileName.Forced("doc.pdf", "application/octet-stream"));
}

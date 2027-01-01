// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Xunit;

namespace Nx.Satellites.Media.Tests;

public sealed class MediaFileNameTests
{
    [Theory]
    [InlineData("photo.exe", "image/png", "photo.png")]
    [InlineData("photo", "image/jpeg", "photo.jpg")]
    [InlineData("a.b.txt", "application/pdf", "a.b.pdf")]
    [InlineData("anim.png", "image/gif", "anim.gif")]
    [InlineData("pic.png", "image/webp", "pic.webp")]
    public void Forced_ReplacesExtensionFromSniffedType(string stored, string sniffed, string expected) =>
        Assert.Equal(expected, MediaFileName.WithSniffedExtension(stored, sniffed));

    [Theory]
    [InlineData("../../etc/passwd.png", "passwd.pdf")]
    [InlineData("..\\..\\win\\passwd.png", "passwd.pdf")]
    [InlineData("C:\\dir\\sub/name.png", "name.pdf")]
    public void Forced_StripsPathSeparatorsOfBothStyles(string stored, string expected) =>
        Assert.Equal(expected, MediaFileName.WithSniffedExtension(stored, "application/pdf"));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData(".png")]
    public void Forced_EmptyStem_BecomesFile(string? stored) =>
        Assert.Equal("file.png", MediaFileName.WithSniffedExtension(stored, "image/png"));

    [Fact]
    public void Forced_LongStem_IsTruncatedTo100() =>
        Assert.Equal(new string('a', 100) + ".pdf", MediaFileName.WithSniffedExtension(new string('a', 300) + ".png", "application/pdf"));

    [Fact]
    public void Forced_AsciiOnly_ReplacesVietnameseLetters()
    {
        Assert.Equal("B_ng_gi_.png", MediaFileName.WithSniffedExtension("Bảng giá.png", "image/png", asciiOnly: true));
        Assert.Equal("file.png", MediaFileName.WithSniffedExtension("ảẹ ơ.jpg", "image/png", asciiOnly: true));
        Assert.Equal("Bảng giá.png", MediaFileName.WithSniffedExtension("Bảng giá.jpg", "image/png"));
    }

    [Fact]
    public void Forced_UnknownType_HasNoExtension() =>
        Assert.Equal("doc", MediaFileName.WithSniffedExtension("doc.pdf", "application/octet-stream"));

    [Theory]
    [InlineData("image/jpeg", "image.jpg")]
    [InlineData("image/png", "image.png")]
    [InlineData("image/gif", "image.gif")]
    [InlineData("image/webp", "image.webp")]
    [InlineData("video/mp4", "video.mp4")]
    [InlineData("video/quicktime", "video.mov")]
    [InlineData("video/webm", "video.webm")]
    [InlineData("audio/mp4", "audio.m4a")]
    [InlineData("audio/mpeg", "audio.mp3")]
    [InlineData("audio/ogg", "audio.ogg")]
    [InlineData("audio/aac", "audio.aac")]
    [InlineData("audio/wav", "audio.wav")]
    [InlineData("application/pdf", "file.pdf")]
    [InlineData("application/octet-stream", "file.bin")]
    public void DefaultFor_MapsEveryKnownType_AndOctetStreamToFileBin(string contentType, string expected) =>
        Assert.Equal(expected, MediaFileName.DefaultFor(contentType));
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text;
using Xunit;

namespace Nx.Satellites.Media.Tests;

public sealed class MediaSnifferTests
{
    private static byte[] Pad(params byte[] head)
    {
        byte[] bytes = new byte[Math.Max(head.Length, 16)];
        head.CopyTo(bytes, 0);
        return bytes;
    }

    private static byte[] Ftyp(string brand)
    {
        byte[] bytes = new byte[16];
        bytes[3] = 0x18;
        Encoding.ASCII.GetBytes("ftyp").CopyTo(bytes, 4);
        Encoding.ASCII.GetBytes(brand).CopyTo(bytes, 8);
        return bytes;
    }

    public static TheoryData<byte[], string> Samples => new()
    {
        { Pad(0xFF, 0xD8, 0xFF, 0xE0), "image/jpeg" },
        { Pad(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A), "image/png" },
        { Encoding.ASCII.GetBytes("GIF89a......"), "image/gif" },
        { Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 "), "image/webp" },
        { Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt "), "audio/wav" },
        { Ftyp("isom"), "video/mp4" },
        { Ftyp("iso2"), "video/mp4" },
        { Ftyp("mp41"), "video/mp4" },
        { Ftyp("mp42"), "video/mp4" },
        { Ftyp("avc1"), "video/mp4" },
        { Ftyp("M4V "), "video/mp4" },
        { Ftyp("qt  "), "video/quicktime" },
        { Ftyp("M4A "), "audio/mp4" },
        { Pad(0x1A, 0x45, 0xDF, 0xA3), "video/webm" },
        { Encoding.ASCII.GetBytes("ID3\u0004\0\0\0\0\0\0\0\0\0"), "audio/mpeg" },
        { Pad(0xFF, 0xFB, 0x90, 0x00), "audio/mpeg" },
        { Encoding.ASCII.GetBytes("OggS\0\u0002\0\0\0\0\0\0"), "audio/ogg" },
        { Encoding.ASCII.GetBytes("%PDF-1.7\n%...."), "application/pdf" },
        { Pad(1, 2, 3, 4), "application/octet-stream" },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Sniff_RecognisesTheMagicBytes(byte[] bytes, string expected)
        => Assert.Equal(expected, MediaSniffer.SniffContentType(bytes));

    [Fact]
    public void Sniff_IgnoresDeclaredContentType()
        => Assert.Equal("image/png", MediaSniffer.SniffContentType(Pad(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)));

    [Fact]
    public void Sniff_HtmlBody_IsOctetStream()
        => Assert.Equal("application/octet-stream", MediaSniffer.SniffContentType("<html><body>hi</body></html>"u8));

    [Fact]
    public void Sniff_EmptyBody_IsOctetStream()
        => Assert.Equal("application/octet-stream", MediaSniffer.SniffContentType([]));

    public static TheoryData<byte[], string> ImageSamples => new()
    {
        { Pad(0xFF, 0xD8, 0xFF, 0xE0), "image/jpeg" },
        { Pad(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A), "image/png" },
        { Encoding.ASCII.GetBytes("GIF89a......"), "image/gif" },
        { Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 "), "image/webp" },
    };

    public static TheoryData<byte[]> NonImageSamples => new()
    {
        { Ftyp("isom") },
        { Ftyp("qt  ") },
        { Pad(0x1A, 0x45, 0xDF, 0xA3) },
        { Encoding.ASCII.GetBytes("ID3\u0004\0\0\0\0\0\0\0\0\0") },
        { Encoding.ASCII.GetBytes("OggS\0\u0002\0\0\0\0\0\0") },
        { Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt ") },
        { Encoding.ASCII.GetBytes("%PDF-1.7\n%....") },
        { Encoding.ASCII.GetBytes("<html><body>hi</body></html>") },
    };

    [Theory]
    [MemberData(nameof(ImageSamples))]
    public void SniffImage_RecognisesTheFourImageTypes(byte[] bytes, string expected)
        => Assert.Equal(expected, MediaSniffer.SniffImageContentType(bytes));

    [Theory]
    [MemberData(nameof(NonImageSamples))]
    public void SniffImage_RecognisesOnlyTheFourImageTypes(byte[] bytes)
        => Assert.Equal("application/octet-stream", MediaSniffer.SniffImageContentType(bytes));

    [Theory]
    [MemberData(nameof(ImageSamples))]
    public void SniffImage_AgreesWithSniffOnImageBytes(byte[] bytes, string expected)
    {
        Assert.Equal(MediaSniffer.SniffContentType(bytes), MediaSniffer.SniffImageContentType(bytes));
        Assert.Equal(expected, MediaSniffer.SniffImageContentType(bytes));
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChannelAttachmentCapabilitiesTests
{
    private const long MiB = 1024L * 1024;

    [Fact]
    public void MessengerMaxTextChars_Is2000()
        => Assert.Equal(2000, ChannelAttachmentCapabilities.MessengerMaxTextChars);

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/gif")]
    [InlineData("image/webp")]
    [InlineData("application/pdf")]
    public void Zalo_AcceptsFourImageTypesAndPdfUpTo25MiB(string contentType)
    {
        ChannelAttachmentRule? rule = ChannelAttachmentCapabilities.Find(ChannelKind.ZaloPersonal, contentType);

        Assert.NotNull(rule);
        Assert.Equal(25 * MiB, rule.MaxBytes);
        Assert.Equal(ChannelAttachmentCapabilities.ZaloMaxBytes, rule.MaxBytes);
    }

    [Fact]
    public void Zalo_ImageAllowsCaptionPdfDoesNot()
    {
        Assert.True(ChannelAttachmentCapabilities.Find(ChannelKind.ZaloPersonal, "image/webp")!.AllowsCaption);
        Assert.True(ChannelAttachmentCapabilities.Find(ChannelKind.ZaloPersonal, "image/png")!.AllowsCaption);
        Assert.False(ChannelAttachmentCapabilities.Find(ChannelKind.ZaloPersonal, "application/pdf")!.AllowsCaption);
    }

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/gif")]
    [InlineData("application/pdf")]
    public void Messenger_AcceptsJpegPngGifAndPdfUpTo20MiB(string contentType)
    {
        ChannelAttachmentRule? rule = ChannelAttachmentCapabilities.Find(ChannelKind.FacebookPage, contentType);

        Assert.NotNull(rule);
        Assert.Equal(20 * MiB, rule.MaxBytes);
        Assert.Equal(ChannelAttachmentCapabilities.MessengerMaxBytes, rule.MaxBytes);
    }

    [Theory]
    [InlineData("image/webp")]
    [InlineData("image/svg+xml")]
    [InlineData("video/mp4")]
    [InlineData("audio/mpeg")]
    public void Messenger_RejectsWebpSvgAndVideo(string contentType) =>
        Assert.Null(ChannelAttachmentCapabilities.Find(ChannelKind.FacebookPage, contentType));

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/gif")]
    [InlineData("application/pdf")]
    public void Messenger_NeverAllowsCaption(string contentType) =>
        Assert.False(ChannelAttachmentCapabilities.Find(ChannelKind.FacebookPage, contentType)!.AllowsCaption);

    [Fact]
    public void Find_IsCaseInsensitiveOnContentType()
    {
        Assert.NotNull(ChannelAttachmentCapabilities.Find(ChannelKind.ZaloPersonal, "IMAGE/PNG"));
        Assert.NotNull(ChannelAttachmentCapabilities.Find(ChannelKind.FacebookPage, "Application/PDF"));
    }

    [Fact]
    public void Find_UnknownKindOrNullContentType_ReturnsNull()
    {
        Assert.Null(ChannelAttachmentCapabilities.Find((ChannelKind)99, "image/png"));
        Assert.Null(ChannelAttachmentCapabilities.Find(ChannelKind.ZaloPersonal, null));
        Assert.Null(ChannelAttachmentCapabilities.Find(ChannelKind.FacebookPage, string.Empty));
    }

    [Fact]
    public void Find_DelegatesToTheTable_ForEveryKindAndContentType()
    {
        foreach (ChannelCapabilities row in ChannelCapabilitiesTable.All)
        {
            foreach (ChannelAttachmentRule rule in row.Attachments)
            {
                Assert.Equal(rule, ChannelAttachmentCapabilities.Find(row.Kind, rule.ContentType));
            }
        }
    }
}

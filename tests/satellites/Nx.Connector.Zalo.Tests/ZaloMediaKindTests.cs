// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Media;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloMediaKindTests
{
    private const string Url = "https://cdn.zadn.vn/f/abc";
    private const string OtherUrl = "https://cdn.zadn.vn/f/def";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    // Built exactly as Program.cs builds it: the full sniffer and the 50 MiB ceiling (only the network is replaced).
    private ZaloMediaRehoster Rehoster(ScriptedHandler handler, long maxBytes = ZaloMediaOptions.DefaultMaxBytes, long videoMaxBytes = ZaloMediaOptions.VideoMaxBytes, ILogger? logger = null)
    {
        GuardedMediaDownloader downloader = new(
            ["zadn.vn"],
            Math.Max(maxBytes, videoMaxBytes),
            TimeSpan.FromSeconds(5),
            MediaSniffer.SniffContentType,
            handler,
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        return new ZaloMediaRehoster(downloader, _blobs, _media, _time, logger ?? NullLogger.Instance, maxBytes, videoMaxBytes);
    }

    private static ScriptedHandler Serving(byte[] body) => new ScriptedHandler().Route(Url, () => MediaBytes.Ok(body));

    private Task<InboundEventAttachment> RehostAsync(ZaloMediaRehoster rehoster, string type, string name = "file")
        => rehoster.RehostAttachmentAsync(_organization, new ZaloAttachment(Url, name, type), default);

    private static void AssertPlaceholder(InboundEventAttachment attachment)
    {
        Assert.Equal(Guid.Empty, attachment.ObjectId);
        Assert.Null(attachment.SourceUrl);
    }

    [Fact]
    public async Task Rehost_VideoMp4_StoredAsVideoMp4()
    {
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Mp4)), "chat.video.msg").ConfigureAwait(true);

        Assert.NotEqual(Guid.Empty, result.ObjectId);
        Assert.Equal("video/mp4", result.ContentType);
        Assert.Equal(MediaBytes.Mp4.Length, result.SizeBytes);
        Assert.NotNull(stored);
        Assert.Equal(StorageObjectPurpose.OmniMedia, stored.Purpose);
        Assert.Matches("^[0-9a-f]{32}/omni-media/[0-9a-f]{32}$", Assert.Single(_blobs.Objects).Key);
    }

    [Fact]
    public async Task Rehost_VoiceAac_StoredAsAudioAac()
    {
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Aac)), "chat.voice", string.Empty).ConfigureAwait(true);

        Assert.Equal("audio/aac", result.ContentType);
        Assert.Equal("audio.aac", stored!.OriginalFileName);
    }

    [Theory]
    [InlineData("ogg")]
    [InlineData("mp4")]
    public async Task Rehost_VoiceOggAndMp4Audio_AreAccepted(string which)
    {
        byte[] body = which == "ogg" ? MediaBytes.Ogg : MediaBytes.Mp4;

        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(body)), "chat.voice").ConfigureAwait(true);

        Assert.NotEqual(Guid.Empty, result.ObjectId);
        Assert.Equal(which == "ogg" ? "audio/ogg" : "video/mp4", result.ContentType);
    }

    [Fact]
    public async Task Rehost_SharedPdf_StoredAsApplicationPdf()
    {
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Pdf)), "share.file", "bao-gia.pdf").ConfigureAwait(true);

        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal("bao-gia.pdf", stored!.OriginalFileName);
    }

    [Fact]
    public async Task Rehost_SharedUnknownBytes_StoredAsOctetStream()
    {
        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving([1, 2, 3, 4, 5, 6, 7, 8])), "share.file", string.Empty).ConfigureAwait(true);

        Assert.Equal("application/octet-stream", result.ContentType);
    }

    [Fact]
    public async Task Rehost_SharedHtml_StoredAsOctetStreamNeverTextHtml()
    {
        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Html)), "share.file", "page.html").ConfigureAwait(true);

        Assert.Equal("application/octet-stream", result.ContentType);
        Assert.Equal("application/octet-stream", Assert.Single(_blobs.Objects.Values).ContentType);
    }

    [Fact]
    public async Task Rehost_VideoDeclaredButJpegBytes_IsPlaceholderAndNothingStored()
    {
        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Jpeg)), "chat.video.msg").ConfigureAwait(true);

        AssertPlaceholder(result);
        Assert.Empty(_blobs.Objects);
        await _media.DidNotReceiveWithAnyArgs().InsertOmniMediaObjectAsync(default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Rehost_PhotoDeclaredButMp4Bytes_IsPlaceholder()
    {
        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Mp4)), "chat.photo").ConfigureAwait(true);

        AssertPlaceholder(result);
        Assert.Empty(_blobs.Objects);
    }

    [Fact]
    public async Task Rehost_VoiceDeclaredButPngBytes_IsPlaceholder()
    {
        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Png)), "chat.voice").ConfigureAwait(true);

        AssertPlaceholder(result);
        Assert.Empty(_blobs.Objects);
    }

    [Fact]
    public async Task Rehost_Avatar_Mp4Bytes_IsRejectedNotStored()
    {
        RehostedMedia? result = await this.Rehoster(Serving(MediaBytes.Mp4)).RehostAvatarAsync(_organization, Url, default).ConfigureAwait(true);

        Assert.Null(result);
        Assert.Empty(_blobs.Objects);
        await _media.DidNotReceiveWithAnyArgs().InsertOmniMediaObjectAsync(default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Rehost_Avatar_PngBytes_StoredAsImagePng()
    {
        RehostedMedia? result = await this.Rehoster(Serving(MediaBytes.Png)).RehostAvatarAsync(_organization, Url, default).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal("image/png", result.ContentType);
    }

    [Fact]
    public async Task Rehost_UnknownProviderType_IsPlaceholderWithoutDownload()
    {
        ScriptedHandler handler = Serving(MediaBytes.Png);

        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(handler), "chat.recommended").ConfigureAwait(true);

        AssertPlaceholder(result);
        Assert.Empty(handler.Requested);
        Assert.Empty(_blobs.Objects);
    }

    [Fact]
    public async Task Rehost_VideoAt50MiB_IsStoredAndAt50MiBPlus1_IsTooLarge()
    {
        // Injected caps (1024 image, 2048 video) stand in for 25 MiB / 50 MiB to keep the test fast.
        InboundEventAttachment atCap = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Oversize(2048, MediaBytes.Mp4)), 1024, 2048), "chat.video.msg").ConfigureAwait(true);
        _blobs.Objects.Clear();
        InboundEventAttachment overCap = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Oversize(2049, MediaBytes.Mp4)), 1024, 2048), "chat.video.msg").ConfigureAwait(true);

        Assert.NotEqual(Guid.Empty, atCap.ObjectId);
        AssertPlaceholder(overCap);
        Assert.Empty(_blobs.Objects);
    }

    [Fact]
    public async Task Rehost_ImageOverMaxBytes_IsPlaceholderEvenWhenUnderVideoCap()
    {
        InboundEventAttachment result = await this.RehostAsync(this.Rehoster(Serving(MediaBytes.Oversize(1500, MediaBytes.Png)), 1024, 2048), "chat.photo").ConfigureAwait(true);

        AssertPlaceholder(result);
        Assert.Empty(_blobs.Objects);
    }

    [Fact]
    public async Task Rehost_TwoConcurrentVideos_NeverDownloadAtOnce()
    {
        ScriptedHandler handler = new ScriptedHandler { Delay = TimeSpan.FromMilliseconds(50) }
            .Route(Url, () => MediaBytes.Ok(MediaBytes.Mp4))
            .Route(OtherUrl, () => MediaBytes.Ok(MediaBytes.Mp4));
        ZaloMediaRehoster rehoster = this.Rehoster(handler);

        InboundEventAttachment[] results = await Task.WhenAll(
            rehoster.RehostAttachmentAsync(_organization, new ZaloAttachment(Url, "a", "chat.video.msg"), default),
            rehoster.RehostAttachmentAsync(_organization, new ZaloAttachment(OtherUrl, "b", "chat.video.msg"), default)).ConfigureAwait(true);

        Assert.All(results, r => Assert.NotEqual(Guid.Empty, r.ObjectId));
        Assert.Equal(2, handler.Requested.Count);
        Assert.Equal(1, handler.MaxInFlight);
    }

    [Fact]
    public async Task Rehost_Logs_NeverContainUrlFileNameOrBytes()
    {
        CapturingLogger logger = new();
        ScriptedHandler handler = new ScriptedHandler().Route("https://x.zadn.vn/secret/token", () => MediaBytes.Ok(MediaBytes.Pdf));

        _ = await this.Rehoster(handler, logger: logger)
            .RehostAttachmentAsync(_organization, new ZaloAttachment("https://x.zadn.vn/secret/token", "secret-name.pdf", "share.file"), default).ConfigureAwait(true);

        string all = string.Join('\n', logger.Lines);
        Assert.NotEmpty(logger.Lines);
        Assert.DoesNotContain("secret-name", all, StringComparison.Ordinal);
        Assert.DoesNotContain("secret/token", all, StringComparison.Ordinal);
        Assert.DoesNotContain("%PDF", all, StringComparison.Ordinal);
        Assert.Contains("application/pdf", all, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("chat.photo", "Image")]
    [InlineData("chat.gif", "Image")]
    [InlineData("chat.video.msg", "Video")]
    [InlineData("chat.voice", "Audio")]
    [InlineData("share.file", "Document")]
    [InlineData("chat.sticker", "Image")]
    public void KindFor_MapsTheProviderTypes(string type, string expected)
        => Assert.Equal(expected, ZaloMediaRehoster.KindFor(type)?.ToString());

    [Fact]
    public void KindFor_UnknownType_IsNull()
        => Assert.Null(ZaloMediaRehoster.KindFor("chat.recommended"));

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Add(formatter(state, exception));
    }
}

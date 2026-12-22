// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Media;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Pins that Zalo wires the full sniffer (the same wiring as <c>Program.cs</c>): the kind rules, not the sniffer, keep avatars image-only.</summary>
public sealed class ZaloMediaSnifferSelectionTests
{
    private const string AvatarUrl = "https://photo.zadn.vn/a/avatar";
    private const string VideoUrl = "https://video.zadn.vn/v/clip";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    // Built exactly as Program.cs builds it: MediaSniffer.SniffContentType (the helper's handler/resolver replace only the network).
    private ZaloMediaRehoster Rehoster(string url, byte[] body)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(url, () => MediaBytes.Ok(body));
        GuardedMediaDownloader downloader = new(["zadn.vn"], ZaloMediaOptions.VideoMaxBytes, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        return new ZaloMediaRehoster(new MediaRehoster(downloader, _blobs, Substitute.For<IMediaObjectStore>(), _time, NullLogger.Instance));
    }

    [Fact]
    public async Task Rehost_Mp4Body_ForAVideoAttachment_StoresVideoMp4()
    {
        ZaloAttachment attachment = new(VideoUrl, "clip.mp4", "chat.video.msg");

        InboundEventAttachment result = await this.Rehoster(VideoUrl, MediaBytes.Mp4).RehostAttachmentAsync(_organization, attachment, default).ConfigureAwait(true);

        Assert.Equal("video/mp4", result.ContentType);
        Assert.Equal("video/mp4", Assert.Single(_blobs.Objects.Values).ContentType);
    }

    [Fact]
    public async Task Rehost_PngBytes_AreStoredAsImagePng()
    {
        MediaRehostResult result = await this.Rehoster(AvatarUrl, MediaBytes.Png).RehostAvatarAsync(_organization, AvatarUrl, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("image/png", result.ContentType);
        System.Collections.Generic.KeyValuePair<string, (byte[] Bytes, string ContentType)> stored = Assert.Single(_blobs.Objects);
        Assert.Equal("image/png", stored.Value.ContentType);
        Assert.Matches("^[0-9a-f]{32}/omni-media/[0-9a-f]{32}$", stored.Key);
    }
}

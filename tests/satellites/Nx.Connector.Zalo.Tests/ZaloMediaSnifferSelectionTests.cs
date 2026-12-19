// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Media;
using Nx.Domain.Identifiers;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Xunit;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Pins that Zalo keeps image-only sniffing (the same wiring as <c>Program.cs</c>), so stored content types do not change.</summary>
public sealed class ZaloMediaSnifferSelectionTests
{
    private const string AvatarUrl = "https://photo.zadn.vn/a/avatar";

    private readonly OrganizationId _org = OrganizationId.NewVersion7();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    // Built exactly as Program.cs builds it: MediaSniffer.SniffImageContentType (the helper's handler/resolver replace only the network).
    private ZaloMediaRehoster Rehoster(byte[] body)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(AvatarUrl, () => MediaBytes.Ok(body));
        GuardedMediaDownloader downloader = new(["zadn.vn"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffImageContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        return new ZaloMediaRehoster(downloader, _blobs, Substitute.For<IMediaObjectStore>(), _time, NullLogger.Instance);
    }

    [Fact]
    public async Task Rehost_Mp4Bytes_AreStoredAsOctetStream()
    {
        byte[] mp4 = new byte[32];
        mp4[3] = 0x18;
        Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4, 4);

        RehostedMedia? result = await this.Rehoster(mp4).RehostAvatarAsync(_org, AvatarUrl, default).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal("application/octet-stream", result.ContentType);
        Assert.Equal("application/octet-stream", Assert.Single(_blobs.Objects.Values).ContentType);
    }

    [Fact]
    public async Task Rehost_PngBytes_AreStoredAsImagePng()
    {
        RehostedMedia? result = await this.Rehoster(MediaBytes.Png).RehostAvatarAsync(_org, AvatarUrl, default).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal("image/png", result.ContentType);
        System.Collections.Generic.KeyValuePair<string, (byte[] Bytes, string ContentType)> stored = Assert.Single(_blobs.Objects);
        Assert.Equal("image/png", stored.Value.ContentType);
        Assert.Matches("^[0-9a-f]{32}/omni-media/[0-9a-f]{32}$", stored.Key);
    }
}

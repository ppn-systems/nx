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
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloMediaGuardTests
{
    private const string AvatarUrl = "https://s120-ava-talk.zadn.vn/a/b/avatar.jpg?token=SECRET";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));

    private ZaloMediaRehoster Rehoster(ScriptedHandler handler, string address)
    {
        GuardedMediaDownloader downloader = new(
            ["zadn.vn"],
            1024 * 1024,
            TimeSpan.FromSeconds(5),
            MediaSniffer.SniffContentType,
            handler,
            (_, _) => Task.FromResult(new[] { IPAddress.Parse(address) }));
        return new ZaloMediaRehoster(downloader, this._blobs, Substitute.For<IMediaObjectStore>(), this._time, NullLogger.Instance);
    }

    [Fact]
    public async Task Rehost_ResolvingToBenchmarkRange_IsRefusedWithoutAnyRequestOrUpload()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(AvatarUrl, () => MediaBytes.Ok(MediaBytes.Png));
        ZaloMediaRehoster rehoster = this.Rehoster(handler, "198.18.0.1");

        RehostedMedia? result = await rehoster.RehostAvatarAsync(this._organization, AvatarUrl, default).ConfigureAwait(true);

        Assert.Null(result);
        Assert.Empty(handler.Requested);
        Assert.Equal(0, this._blobs.Puts);
        Assert.Empty(this._blobs.Objects);
    }

    [Fact]
    public async Task Rehost_EmptyBody_IsNotStored()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(AvatarUrl, () => MediaBytes.Ok([]));
        ZaloMediaRehoster rehoster = this.Rehoster(handler, "8.8.8.8");

        RehostedMedia? result = await rehoster.RehostAvatarAsync(this._organization, AvatarUrl, default).ConfigureAwait(true);

        Assert.Null(result);
        _ = Assert.Single(handler.Requested);
        Assert.Equal(0, this._blobs.Puts);
    }

    [Fact]
    public void ZaloSuffixes_StayInZaloOptions()
    {
        Assert.True(GuardedMediaDownloader.IsAllowedHost("s120-ava-talk.zadn.vn", ZaloMediaOptions.DefaultHostSuffixes));
        Assert.False(GuardedMediaDownloader.IsAllowedHost("xzadn.vn", ZaloMediaOptions.DefaultHostSuffixes));
        Assert.False(GuardedMediaDownloader.IsAllowedHost("zadn.vn.example", ZaloMediaOptions.DefaultHostSuffixes));
    }
}

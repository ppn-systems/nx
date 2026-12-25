// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>The profile check: whose messages queue it, what it hands to the store, and when it may run again.</summary>
public sealed class ZaloContactProfileTests
{
    private const string AvatarUrl = "https://s120-ava-talk.zadn.vn/secret-path/c.jpg?token=SECRET-QUERY";
    private const string Peer = "peer-secret-id";
    private const string ProfileName = "Tên Bí Mật";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly Guid _contact = Guid.CreateVersion7();
    private readonly IContactAvatarStore _avatars = Substitute.For<IContactAvatarStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();

    public ZaloContactProfileTests()
    {
        this.ContactExists(sourceHash: null);
        this.ProfileIs(ProfileName, AvatarUrl);
    }

    [Fact]
    public async Task TheAccountsOwnDirectMessage_QueuesTheProfileCheck()
    {
        IInboundEventStore events = Substitute.For<IInboundEventStore>();
        _ = events.TryEnqueueInboundEventAsync(default, default, default!, default!, default).ReturnsForAnyArgs(true);
        TaskCompletionSource<string> named = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _avatars.SetContactProfileNameAsync(_organization, _contact, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = named.TrySetResult(call.Arg<string>());
                return true;
            });
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        ZaloInboundMapper mapper = new(events, NullLogger.Instance, avatars: refresher);
        ZaloMessageEvent own = TestData.Message() with { IsSelf = true, ThreadId = Peer };
        using CancellationTokenSource stop = new();
        Task worker = refresher.RunAsync(stop.Token);

        _ = await mapper.HandleAsync(_organization, _account, own, default, TestData.Session(TestData.Material())).ConfigureAwait(true);

        Assert.Equal(ProfileName, await named.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
        await stop.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);
        _ = _api.Received(1).GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheProfileName_IsHandedToTheStore_Trimmed_AlsoWhenThereIsNoPicture()
    {
        this.ProfileIs("  " + ProfileName + " ", string.Empty);

        string outcome = await this.Refresher(new ScriptedHandler()).ProcessAsync(this.Job(), default).ConfigureAwait(true);

        Assert.Equal("no_avatar", outcome);
        _ = await _avatars.Received(1).SetContactProfileNameAsync(_organization, _contact, ProfileName, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ABlankProfileName_IsNotWritten()
    {
        this.ProfileIs(" ", string.Empty);

        _ = await this.Refresher(new ScriptedHandler()).ProcessAsync(this.Job(), default).ConfigureAwait(true);

        _ = await _avatars.DidNotReceiveWithAnyArgs().SetContactProfileNameAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task SeveralQueuedChecksOfOneContact_ReachTheProviderOnce()
    {
        this.ProfileIs(ProfileName, string.Empty);
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());

        string first = await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true);
        string second = await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true);

        Assert.Equal(("no_avatar", "skipped"), (first, second));
        _ = _api.Received(1).GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AfterFailures_TheNextCheckWaitsTenMinutes_ThenAnHour_SixHours_AndADay()
    {
        _ = _api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("provider"));
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        Assert.Equal("failed (provider)", await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true));

        foreach (TimeSpan wait in (TimeSpan[])[TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromHours(24), TimeSpan.FromHours(24)])
        {
            _time.Advance(wait - TimeSpan.FromSeconds(1));
            Assert.False(this.Enqueue(refresher));
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(this.Enqueue(refresher));
            Assert.Equal("failed (provider)", await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ASuccessAfterAFailure_WaitsAWeekAgain_AndForgetsTheFailures()
    {
        _ = _api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>())
            .Returns(
                _ => throw new InvalidOperationException("provider"),
                _ => Task.FromResult(new ZaloUserProfile(Peer, ProfileName, string.Empty)),
                _ => throw new InvalidOperationException("provider"));
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        _ = await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal("no_avatar", await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        Assert.False(this.Enqueue(refresher));
        _time.Advance(TimeSpan.FromSeconds(1));
        _ = await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.True(this.Enqueue(refresher));
    }

    [Theory]
    [InlineData("no_avatar")]
    [InlineData("unchanged")]
    [InlineData("updated")]
    public async Task ACheckThatDidNotFail_WaitsAWeek(string expected)
    {
        this.ContactExists(expected == "unchanged" ? ZaloAvatarRefresher.HashSource(AvatarUrl) : null);
        this.ProfileIs(ProfileName, expected == "no_avatar" ? string.Empty : AvatarUrl);
        _ = _avatars.SetContactAvatarAsync(default, default, default, default!, default).ReturnsForAnyArgs(true);
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler().Route(AvatarUrl, () => MediaBytes.Ok(MediaBytes.Png)));

        Assert.Equal(expected, await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        Assert.False(this.Enqueue(refresher));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(this.Enqueue(refresher));
    }

    [Theory]
    [InlineData("host", "failed (host refused)")]
    [InlineData("large", "failed (too large)")]
    [InlineData("type", "failed (type refused)")]
    [InlineData("download", "failed (download)")]
    [InlineData("bucket", "failed (storage)")]
    [InlineData("record", "failed (storage)")]
    [InlineData("contact", "failed (storage)")]
    [InlineData("database", "failed (storage)")]
    public async Task TheLoggedOutcome_NamesTheCause_AndNothingElse(string fault, string expected)
    {
        string url = fault == "host" ? "https://evil.example/secret-path/c.jpg" : AvatarUrl;
        this.ProfileIs(ProfileName, url);
        ScriptedHandler handler = new();
        _ = fault switch
        {
            "large" => handler.Route(url, static () => MediaBytes.Ok([.. MediaBytes.Png, .. new byte[2048]])),
            "type" => handler.Route(url, static () => MediaBytes.Ok("<html></html>"u8.ToArray())),
            "download" => handler.Route(url, static () => new HttpResponseMessage(HttpStatusCode.NotFound)),
            _ => handler.Route(url, static () => MediaBytes.Ok(MediaBytes.Png)),
        };
        if (fault == "bucket")
        {
            _blobs.Fail = true;
        }

        if (fault == "record")
        {
            _ = _media.InsertOmniMediaObjectAsync(default, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        }

        _ = _avatars.SetContactAvatarAsync(default, default, default, default!, default).ReturnsForAnyArgs(fault != "contact");
        if (fault == "database")
        {
            _ = _avatars.GetContactAvatarStateAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        }

        string outcome = await this.Refresher(handler).ProcessAsync(this.Job(), default).ConfigureAwait(true);

        Assert.Equal(expected, outcome);
        Assert.Contains(_logger.Lines, line => line.EndsWith("was " + expected + ".", StringComparison.Ordinal));
        foreach (string secret in (string[])["secret-path", "SECRET-QUERY", "zadn.vn", "evil.example", Peer, ProfileName])
        {
            Assert.DoesNotContain(_logger.Lines, line => line.Contains(secret, StringComparison.Ordinal));
        }
    }

    private void ContactExists(string? sourceHash)
        => _ = _avatars.GetContactAvatarStateAsync(_organization, _account, Peer, Arg.Any<CancellationToken>())
            .Returns(new ContactAvatarState(_contact, sourceHash));

    private void ProfileIs(string name, string avatarUrl)
        => _ = _api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>())
            .Returns(new ZaloUserProfile(Peer, name, avatarUrl));

    private ZaloAvatarRefresher Refresher(ScriptedHandler handler)
    {
        GuardedMediaDownloader downloader = new(["zadn.vn"], 1024, TimeSpan.FromSeconds(30), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        ZaloMediaRehoster rehoster = new(new MediaRehoster(downloader, _blobs, _media, _time, NullLogger.Instance));
        return new ZaloAvatarRefresher(_avatars, _api, rehoster, _time, _logger);
    }

    private bool Enqueue(ZaloAvatarRefresher refresher)
        => refresher.Enqueue(_organization, _account, Peer, TestData.Session(TestData.Material()));

    private ZaloAvatarRefresher.AvatarJob Job()
        => ZaloAvatarRefresher.AvatarJob.ForContact(_organization, _account, Peer, TestData.Session(TestData.Material()));
}

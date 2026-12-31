// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Inbound;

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
        ZaloInboundMapper mapper = new(events, NullLogger.Instance, TestData.Recalls(), avatars: refresher);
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

    [Theory]
    [InlineData("host")]
    [InlineData("large")]
    [InlineData("type")]
    public async Task ARefusedPicture_WaitsAWeek(string fault)
    {
        string url = fault == "host" ? "https://evil.example/c.jpg" : AvatarUrl;
        this.ProfileIs(ProfileName, url);
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler().Route(
            url,
            () => MediaBytes.Ok(fault == "large" ? [.. MediaBytes.Png, .. new byte[2048]] : "<html></html>"u8.ToArray())));
        Assert.StartsWith("failed", await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true), StringComparison.Ordinal);

        _time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        Assert.False(this.Enqueue(refresher));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(this.Enqueue(refresher));
    }

    [Theory]
    [InlineData("download")]
    [InlineData("bucket")]
    public async Task APassingFailureOfThePicture_WaitsTenMinutes(string fault)
    {
        _blobs.Fail = fault == "bucket";
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler().Route(
            AvatarUrl,
            () => fault == "download" ? new HttpResponseMessage(HttpStatusCode.BadGateway) : MediaBytes.Ok(MediaBytes.Png)));
        Assert.StartsWith("failed", await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true), StringComparison.Ordinal);

        _time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.False(this.Enqueue(refresher));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(this.Enqueue(refresher));
    }

    [Fact]
    public async Task ARefusedGroupPicture_ThatChanged_IsDueAtOnce()
    {
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "group:g", Arg.Any<CancellationToken>())
            .Returns(new ContactAvatarState(_contact, null));
        ZaloAvatarRefresher.AvatarJob job = ZaloAvatarRefresher.AvatarJob.ForGroup(_organization, _account, "g", "https://evil.example/1.jpg");
        Assert.Equal("failed (host refused)", await refresher.ProcessAsync(job, default).ConfigureAwait(true));

        Assert.False(refresher.EnqueueGroup(_organization, _account, "g", "https://evil.example/1.jpg"));
        Assert.True(refresher.EnqueueGroup(_organization, _account, "g", "https://evil.example/2.jpg"));
    }

    [Fact]
    public async Task ProfileCallsOfOneAccount_AreTwoSecondsApart_AndAnotherAccountDoesNotWait()
    {
        Guid other = Guid.CreateVersion7();
        List<string> called = this.RecordProfileCalls(out Func<string, Task> seen);
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        ZaloSession session = TestData.Session(TestData.Material());
        using CancellationTokenSource stop = new();
        Task worker = refresher.RunAsync(stop.Token);

        Assert.True(refresher.Enqueue(_organization, _account, "first", session));
        await seen("first").ConfigureAwait(true);
        Assert.True(refresher.Enqueue(_organization, _account, "second", session));
        // Queued after the paced one, and served while that one still waits.
        Assert.True(refresher.Enqueue(_organization, other, "other", session));
        await seen("other").ConfigureAwait(true);
        Assert.Equal(["first", "other"], Snapshot(called));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, Snapshot(called).Length);
        Task second = seen("second");

        // The waiting lane may register its delay after this thread gets here, so the clock moves until the call arrives.
        for (int i = 0; i < 3000 && !second.IsCompleted; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(10, stop.Token).ConfigureAwait(true);
        }

        await second.ConfigureAwait(true);
        await stop.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);
    }

    [Fact]
    public async Task ShutdownEndsAWaitForTheNextProfileCall()
    {
        List<string> called = this.RecordProfileCalls(out Func<string, Task> seen);
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        ZaloSession session = TestData.Session(TestData.Material());
        using CancellationTokenSource stop = new();
        Task worker = refresher.RunAsync(stop.Token);
        Assert.True(refresher.Enqueue(_organization, _account, "first", session));
        await seen("first").ConfigureAwait(true);
        Assert.True(refresher.Enqueue(_organization, _account, "second", session));

        await stop.CancelAsync().ConfigureAwait(true);
        await worker.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(["first"], Snapshot(called));
    }

    [Fact]
    public async Task ThreeProviderFailuresInARow_PauseTheAccountsProfileCallsForHalfAnHour()
    {
        _ = _avatars.GetContactAvatarStateAsync(default, default, default!, default).ReturnsForAnyArgs(new ContactAvatarState(_contact, null));
        _ = _api.GetUserProfileAsync(default!, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("refused"));
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        ZaloSession session = TestData.Session(TestData.Material());
        async Task<string> CheckAsync(string user, Guid account)
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            return await refresher.ProcessAsync(ZaloAvatarRefresher.AvatarJob.ForContact(_organization, account, user, session), default).ConfigureAwait(true);
        }

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal("failed (provider)", await CheckAsync("u" + i, _account).ConfigureAwait(true));
        }

        Assert.Equal("paused", await CheckAsync("u3", _account).ConfigureAwait(true));
        Assert.Equal("failed (provider)", await CheckAsync("u3", Guid.CreateVersion7()).ConfigureAwait(true));
        _ = _api.ReceivedWithAnyArgs(4).GetUserProfileAsync(default!, default!, default);

        // Nothing was stamped for the dropped check, so it runs as soon as the pause ends.
        _time.Advance(TimeSpan.FromMinutes(30));
        Assert.True(refresher.Enqueue(_organization, _account, "u3", session));
        Assert.Equal("failed (provider)", await CheckAsync("u3", _account).ConfigureAwait(true));
        Assert.Equal("failed (provider)", await CheckAsync("u4", _account).ConfigureAwait(true));
    }

    [Fact]
    public async Task ASuccessfulProfileCall_StartsTheCountOfFailuresAgain()
    {
        _ = _avatars.GetContactAvatarStateAsync(default, default, default!, default).ReturnsForAnyArgs(new ContactAvatarState(_contact, null));
        _ = _api.GetUserProfileAsync(default!, default!, default).ReturnsForAnyArgs(
            call => call.ArgAt<string>(1).StartsWith("ok", StringComparison.Ordinal)
                ? Task.FromResult(new ZaloUserProfile("x", string.Empty, string.Empty))
                : throw new InvalidOperationException("refused"));
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());
        ZaloSession session = TestData.Session(TestData.Material());

        List<string> outcomes = [];
        foreach (string user in (string[])["a", "b", "ok", "c", "d", "e", "f"])
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            outcomes.Add(await refresher.ProcessAsync(ZaloAvatarRefresher.AvatarJob.ForContact(_organization, _account, user, session), default).ConfigureAwait(true));
        }

        const string Failed = "failed (provider)";
        Assert.Equal([Failed, Failed, "no_avatar", Failed, Failed, Failed, "paused"], outcomes);
    }

    [Fact]
    public async Task ANulCharacter_IsRemovedFromTheProfileName()
    {
        this.ProfileIs("Tên\0 Bí Mật\0", string.Empty);

        _ = await this.Refresher(new ScriptedHandler()).ProcessAsync(this.Job(), default).ConfigureAwait(true);

        _ = await _avatars.Received(1).SetContactProfileNameAsync(_organization, _contact, ProfileName, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ANameWriteThatFails_DoesNotStopThePicture()
    {
        _ = _avatars.SetContactProfileNameAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        _ = _avatars.SetContactAvatarAsync(default, default, default, default!, default).ReturnsForAnyArgs(true);
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler().Route(AvatarUrl, () => MediaBytes.Ok(MediaBytes.Png)));

        Assert.Equal("updated", await refresher.ProcessAsync(this.Job(), default).ConfigureAwait(true));
    }

    private static string[] Snapshot(List<string> calls)
    {
        lock (calls)
        {
            return [.. calls];
        }
    }

    // The users asked for, in order, and a task for the call of one of them.
    private List<string> RecordProfileCalls(out Func<string, Task> seen)
    {
        List<string> calls = [];
        ConcurrentDictionary<string, TaskCompletionSource> signals = new(StringComparer.Ordinal);
        TaskCompletionSource Signal(string user) => signals.GetOrAdd(user, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        seen = user => Signal(user).Task.WaitAsync(TimeSpan.FromSeconds(30));
        _ = _avatars.GetContactAvatarStateAsync(default, default, default!, default).ReturnsForAnyArgs(new ContactAvatarState(_contact, null));
        _ = _api.GetUserProfileAsync(default!, default!, default).ReturnsForAnyArgs(call =>
        {
            string user = call.ArgAt<string>(1);
            lock (calls)
            {
                calls.Add(user);
            }

            _ = Signal(user).TrySetResult();
            return Task.FromResult(new ZaloUserProfile(user, string.Empty, string.Empty));
        });
        return calls;
    }

    private void ContactExists(string? sourceHash)
        => _ = _avatars.GetContactAvatarStateAsync(_organization, _account, Peer, Arg.Any<CancellationToken>())
            .Returns(new ContactAvatarState(_contact, sourceHash));

    private void ProfileIs(string name, string avatarUrl)
        => _ = _api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>())
            .Returns(new ZaloUserProfile(Peer, name, avatarUrl));

    [Fact]
    public async Task ARefusedProfileOfAPersonWhoAskedToBeAFriend_IsLeftDue_AndDoesNotPauseTheAccount()
    {
        this.ContactExists(sourceHash: null);
        _ = _api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Peer, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("refused"));
        ZaloAvatarRefresher refresher = this.Refresher(new ScriptedHandler());

        for (int i = 0; i < 4; i++)
        {
            Task<string> check = refresher.ProcessAsync(this.Job() with { Stranger = true }, CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal("retry_profile", await check.ConfigureAwait(true));
        }

        // Four refusals would have paused the account had they counted: a contact's check still reads the profile.
        this.ProfileIs("Lan", string.Empty);
        Task<string> other = refresher.ProcessAsync(this.Job(), CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal("no_avatar", await other.ConfigureAwait(true));
    }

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

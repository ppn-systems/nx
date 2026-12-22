// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloConversationMarkerPullerTests
{
    private const string Thread = "thread-secret-5151";
    private const string Uid = "uid-1";

    private static readonly Regex s_guid = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(5);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConversationMarkerPullStore _store = Substitute.For<IConversationMarkerPullStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloMarkerApi _api = Substitute.For<IZaloMarkerApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
    private readonly ZaloMarkerAccountThrottle _throttle = new();
    private readonly CapturingLogger _log = new();
    private readonly ZaloConversationMarkerPuller _puller;
    private readonly DateTimeOffset _readAt = new(2026, 12, 20, 9, 59, 0, TimeSpan.Zero);
    private readonly Guid _conversation = Guid.CreateVersion7();
    private ZaloSession _session = TestData.Session(TestData.Material(Uid));

    public ZaloConversationMarkerPullerTests()
    {
        _puller = new ZaloConversationMarkerPuller(_store, _accounts, _sessions, _api, _throttle, _time, s_callTimeout, _log);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(_ => _session);
        _ = _store.ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(
            new ConversationMarkerLocalSnapshot(_readAt, [new ConversationMarkerLocalState { ConversationId = _conversation, ProviderThreadId = Thread, ConversationKind = ChannelConversationKind.Direct }]));
        _ = _store.ApplyPulledMarkersAsync(default, default, default!, default, default).ReturnsForAnyArgs(1);
        this.ProviderReturns(["other"], [], []);
    }

    [Fact]
    public async Task FirstPass_AfterConnect_ReadsLocalFirst_ThenProvider_ThenApplies()
    {
        this.ProviderReturns([Thread], [], []);
        await this.RunAsync();
        Received.InOrder(() =>
        {
            _ = _store.ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
            _ = _api.GetPinnedAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
            _ = _api.GetMutedAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
            _ = _api.GetUnreadMarksAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
            _ = _store.ApplyPulledMarkersAsync(_organization, _account, Arg.Any<IReadOnlyList<ConversationMarkerPulledChange>>(), _readAt, Arg.Any<CancellationToken>());
        });
        _ = await _store.Received(1).ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
        _ = await _api.Received(1).GetPinnedAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
        _ = await _api.Received(1).GetMutedAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
        _ = await _api.Received(1).GetUnreadMarksAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SameSessionBeforeInterval_NoCallsAtAll()
    {
        await this.RunAsync();
        _store.ClearReceivedCalls();
        _api.ClearReceivedCalls();
        _time.Advance(ConversationMarkerPolicy.PullInterval - TimeSpan.FromSeconds(1));
        await this.RunAsync();
        Assert.Empty(_store.ReceivedCalls());
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task NewSessionObject_PullsAgainImmediately()
    {
        await this.RunAsync();
        _session = TestData.Session(TestData.Material(Uid));
        await this.RunAsync();
        _ = await _store.Received(2).ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AfterPullInterval_PullsAgain_OnFakeClock()
    {
        await this.RunAsync();
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        _ = await _store.Received(2).ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RateLimit_NoApply_PausesAccount_SecondBlockDoubles()
    {
        _ = _api.GetPinnedAsync(default!, default).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<string>>(new ZaloApiException("too many requests", 429)));
        await this.RunAsync();
        _ = await _store.DidNotReceiveWithAnyArgs().ApplyPulledMarkersAsync(default, default, default!, default, default);
        Assert.True(_throttle.IsBlocked(_account, _time.GetUtcNow(), out DateTimeOffset until));
        Assert.Equal(_time.GetUtcNow().AddMinutes(2), until);

        // Blocked: no further call until the pause elapsed.
        _api.ClearReceivedCalls();
        await this.RunAsync();
        Assert.Empty(_api.ReceivedCalls());

        _time.Advance(TimeSpan.FromMinutes(2));
        await this.RunAsync();
        Assert.True(_throttle.IsBlocked(_account, _time.GetUtcNow(), out DateTimeOffset second));
        Assert.Equal(_time.GetUtcNow().AddMinutes(4), second);
    }

    [Fact]
    public async Task ThrottleSetByPushFlusher_SkipsThePull_AndSharedInstanceIsUsed()
    {
        ZaloConversationMarkerFlusher flusher = new(
            Substitute.For<IConversationMarkerPushStore>(), _accounts, _sessions, _api, _throttle, _time, s_callTimeout, _log);
        Assert.NotNull(flusher);
        _ = _throttle.RegisterBlock(_account, _time.GetUtcNow());
        await this.RunAsync();
        Assert.Empty(_store.ReceivedCalls());
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task ProviderFailure_NoApply_RetryDelayGrows()
    {
        _ = _api.GetMutedAsync(default!, default).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<ZaloMutedConversation>>(new InvalidOperationException("boom " + Thread)));
        await this.RunAsync();
        _ = await _store.DidNotReceiveWithAnyArgs().ApplyPulledMarkersAsync(default, default, default!, default, default);
        _time.Advance(ConversationMarkerPolicy.RetryDelay(1) - TimeSpan.FromSeconds(1));
        await this.RunAsync();
        _ = await _store.Received(1).ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
        _time.Advance(TimeSpan.FromSeconds(1));
        await this.RunAsync();
        _ = await _store.Received(2).ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
        _time.Advance(ConversationMarkerPolicy.RetryDelay(2) - TimeSpan.FromSeconds(1));
        await this.RunAsync();
        _ = await _store.Received(2).ReadMarkerStatesAsync(_organization, _account, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AllChangesGuarded_AppliedWithTheReadAtOfTheLocalSnapshot()
    {
        this.ProviderReturns([Thread], [], []);
        await this.RunAsync();
        _ = await _store.Received(1).ApplyPulledMarkersAsync(
            _organization,
            _account,
            Arg.Is<IReadOnlyList<ConversationMarkerPulledChange>>(c => c.Count == 1 && c[0].ConversationId == _conversation && c[0].Change.Kind == ConversationMarkerKind.Pin && c[0].Change.Enabled),
            _readAt,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoChanges_DoesNotCallApply()
    {
        await this.RunAsync();
        _ = await _store.DidNotReceiveWithAnyArgs().ApplyPulledMarkersAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task NoLiveSession_NoStoreNoApiCall()
    {
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        await this.RunAsync();
        Assert.Empty(_store.ReceivedCalls());
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task AccountNotActive_NoCalls()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, ChannelAccountState.Degraded));
        await this.RunAsync();
        Assert.Empty(_store.ReceivedCalls());
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task EveryStoreCallCarriesTheAccountsOrganizationId()
    {
        this.ProviderReturns([Thread], [], []);
        await this.RunAsync();
        Assert.NotEmpty(_store.ReceivedCalls());
        foreach (NSubstitute.Core.ICall call in _store.ReceivedCalls())
        {
            Assert.Equal(_organization, call.GetArguments().OfType<OrganizationId>().Single());
            Assert.Equal(_account, call.GetArguments().OfType<Guid>().Single(g => g == _account));
        }
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        using CancellationTokenSource cts = new();
        _ = _api.GetPinnedAsync(default!, default).ReturnsForAnyArgs(_ => CancelAsync(cts));
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _puller.ProcessAccountAsync(_organization, _account, cts.Token));
        _ = await _store.DidNotReceiveWithAnyArgs().ApplyPulledMarkersAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task Logs_NeverContainThreadIdsUidOrDigitRuns()
    {
        this.ProviderReturns([Thread], [], []);
        await this.RunAsync();
        _ = _api.GetMutedAsync(default!, default).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<ZaloMutedConversation>>(new ZaloApiException("fail " + Thread + " " + Uid, 5)));
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        Assert.NotEmpty(_log.Lines);
        foreach (string line in _log.Lines)
        {
            Assert.DoesNotContain(Thread, line, StringComparison.Ordinal);
            Assert.DoesNotContain(Uid, line, StringComparison.Ordinal);
            Assert.DoesNotMatch(new Regex(@"\d{8,}", RegexOptions.None, TimeSpan.FromSeconds(1)), s_guid.Replace(line, string.Empty));
        }
    }

    [Fact]
    public async Task ProviderMuteSeconds_BecomeUtcInstants()
    {
        this.ProviderReturns([], [new ZaloMutedConversation(Thread, false, 1_800_000_000), new ZaloMutedConversation("x", false, -1)], []);
        await this.RunAsync();
        _ = await _store.Received(1).ApplyPulledMarkersAsync(
            _organization,
            _account,
            Arg.Is<IReadOnlyList<ConversationMarkerPulledChange>>(c => c.Count == 1
                && c[0].Change.Kind == ConversationMarkerKind.Mute
                && c[0].Change.MuteUntil == DateTimeOffset.FromUnixTimeSeconds(1_800_000_000)),
            _readAt,
            Arg.Any<CancellationToken>());
    }

    private static async Task<IReadOnlyList<string>> CancelAsync(CancellationTokenSource cts)
    {
        await cts.CancelAsync().ConfigureAwait(false);
        throw new OperationCanceledException(cts.Token);
    }

    private void LocalMarked(Guid account, Guid conversation)
        => _ = _store.ReadMarkerStatesAsync(_organization, account, Arg.Any<CancellationToken>()).Returns(
            new ConversationMarkerLocalSnapshot(
                _readAt,
                [new ConversationMarkerLocalState { ConversationId = conversation, ProviderThreadId = Thread, ConversationKind = ChannelConversationKind.Direct, Pinned = true, MutedUntil = ConversationMarkerPolicy.MuteForever, ManualUnread = true }]));

    private List<IReadOnlyList<ConversationMarkerPulledChange>> Applied()
        => [.. _store.ReceivedCalls()
            .Where(static c => c.GetMethodInfo().Name == nameof(IConversationMarkerPullStore.ApplyPulledMarkersAsync))
            .Select(static c => (IReadOnlyList<ConversationMarkerPulledChange>)c.GetArguments()[2]!)];

    private static void AssertAllCleared(IReadOnlyList<ConversationMarkerPulledChange> changes)
    {
        Assert.Equal(3, changes.Count);
        Assert.All(changes, static c => Assert.False(c.Change.Enabled));
        Assert.Contains(changes, static c => c.Change.Kind == ConversationMarkerKind.Pin);
        Assert.Contains(changes, static c => c.Change.Kind == ConversationMarkerKind.Mute);
        Assert.Contains(changes, static c => c.Change.Kind == ConversationMarkerKind.ManualUnread);
    }

    [Fact]
    public async Task EmptyLists_ClearOnlyOnTheSecondConsecutiveSuccessfulPass()
    {
        this.LocalMarked(_account, _conversation);
        this.ProviderReturns([], [], []);

        await this.RunAsync();
        Assert.Empty(this.Applied());

        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        IReadOnlyList<ConversationMarkerPulledChange> applied = Assert.Single(this.Applied());
        AssertAllCleared(applied);
        _ = await _store.Received(1).ApplyPulledMarkersAsync(_organization, _account, Arg.Any<IReadOnlyList<ConversationMarkerPulledChange>>(), _readAt, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NonEmptyReadBetween_ResetsTheConfirmation()
    {
        this.LocalMarked(_account, _conversation);
        this.ProviderReturns([], [], []);
        await this.RunAsync();
        this.ProviderReturns([Thread], [new ZaloMutedConversation(Thread, false, -1)], [new ZaloUnreadMark(Thread, false, string.Empty, string.Empty)]);
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        this.ProviderReturns([], [], []);
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        Assert.Empty(this.Applied());

        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        AssertAllCleared(Assert.Single(this.Applied()));
    }

    [Fact]
    public async Task FailedReadBetween_ResetsTheConfirmation_AndNeverClears()
    {
        this.LocalMarked(_account, _conversation);
        this.ProviderReturns([], [], []);
        await this.RunAsync();

        _ = _api.GetMutedAsync(default!, default).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<ZaloMutedConversation>>(new InvalidOperationException("boom")));
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        Assert.Empty(this.Applied());

        this.ProviderReturns([], [], []);
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();
        Assert.Empty(this.Applied());
    }

    [Fact]
    public async Task NewSessionObject_ResetsTheConfirmation()
    {
        this.LocalMarked(_account, _conversation);
        this.ProviderReturns([], [], []);
        await this.RunAsync();

        _session = TestData.Session(TestData.Material(Uid));
        await this.RunAsync();

        Assert.Empty(this.Applied());
    }

    [Fact]
    public async Task ConfirmationIsPerKind()
    {
        this.LocalMarked(_account, _conversation);
        this.ProviderReturns([], [new ZaloMutedConversation(Thread, false, -1)], [new ZaloUnreadMark(Thread, false, string.Empty, string.Empty)]);
        await this.RunAsync();
        _time.Advance(ConversationMarkerPolicy.PullInterval);
        await this.RunAsync();

        IReadOnlyList<ConversationMarkerPulledChange> applied = Assert.Single(this.Applied());
        ConversationMarkerPulledChange change = Assert.Single(applied);
        Assert.Equal(ConversationMarkerKind.Pin, change.Change.Kind);
        Assert.False(change.Change.Enabled);
    }

    [Fact]
    public async Task ConfirmationIsPerAccount()
    {
        Guid other = Guid.CreateVersion7();
        ZaloSession otherSession = TestData.Session(TestData.Material("uid-2"));
        _ = _accounts.GetChannelAccountAsync(_organization, other, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, other));
        _ = _sessions.GetSession(other).Returns(otherSession);
        this.LocalMarked(_account, _conversation);
        this.LocalMarked(other, Guid.CreateVersion7());
        this.ProviderReturns([], [], []);

        await this.RunAsync();
        await this.RunAsync(other);

        Assert.Empty(this.Applied());
    }

    private void ProviderReturns(IReadOnlyList<string> pinned, IReadOnlyList<ZaloMutedConversation> muted, IReadOnlyList<ZaloUnreadMark> unread)
    {
        _ = _api.GetPinnedAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(pinned));
        _ = _api.GetMutedAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(muted));
        _ = _api.GetUnreadMarksAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(unread));
    }

    private Task RunAsync() => this.RunAsync(_account);

    private async Task RunAsync(Guid account)
    {
        Task pass = _puller.ProcessAccountAsync(_organization, account, CancellationToken.None);
        for (int i = 0; i < 2000 && !pass.IsCompleted; i++)
        {
            await Task.Yield();
            _time.Advance(ConversationMarkerPolicy.CallSpacing);
        }

        await pass.ConfigureAwait(false);
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (this.Lines)
            {
                this.Lines.Add(formatter(state, exception) + (exception is null ? string.Empty : "|" + exception.Message));
            }
        }
    }
}

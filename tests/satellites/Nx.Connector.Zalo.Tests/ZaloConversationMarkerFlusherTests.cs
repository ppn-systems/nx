// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloConversationMarkerFlusherTests
{
    private const string Thread = "thread-secret-5151";
    private const string Uid = "uid-1";

    private static readonly Regex s_guid = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(5);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConversationMarkerPushStore _pushes = Substitute.For<IConversationMarkerPushStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloMarkerApi _api = Substitute.For<IZaloMarkerApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _log = new();
    private readonly ZaloConversationMarkerFlusher _flusher;

    public ZaloConversationMarkerFlusherTests()
    {
        _flusher = new ZaloConversationMarkerFlusher(_pushes, _accounts, _sessions, _api, new ZaloMarkerAccountThrottle(), _time, s_callTimeout, _log);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material(Uid)));
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.CompletedTask);
        _ = _api.SetMutedAsync(default!, default!, default, default, default, default).ReturnsForAnyArgs(Task.CompletedTask);
        _ = _api.SetUnreadMarkAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.CompletedTask);
    }

    [Fact]
    public async Task NothingDue_NoAccountLookupNoCalls()
    {
        this.Claim();
        await this.RunAsync();
        _ = await _accounts.DidNotReceiveWithAnyArgs().GetChannelAccountAsync(default, default, default);
        await _api.DidNotReceiveWithAnyArgs().SetPinnedAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task Pin_Direct_CallsApiWithUserThreadType_ThenCompletes()
    {
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, enabled: true);
        this.Claim(row);
        await this.RunAsync();
        await _api.Received(1).SetPinnedAsync(Arg.Any<ZaloSession>(), Thread, ZaloThreadType.User, true, Arg.Any<CancellationToken>());
        await _pushes.Received(1).CompleteMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Pin_Group_UsesGroupThreadType()
    {
        this.Claim(this.Row(ConversationMarkerKind.Pin, enabled: false, conversationKind: ChannelConversationKind.Group));
        await this.RunAsync();
        await _api.Received(1).SetPinnedAsync(Arg.Any<ZaloSession>(), Thread, ZaloThreadTypes.ForKind(ChannelConversationKind.Group), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ManualUnread_CallsUnreadMark()
    {
        this.Claim(this.Row(ConversationMarkerKind.ManualUnread, enabled: true));
        await this.RunAsync();
        await _api.Received(1).SetUnreadMarkAsync(Arg.Any<ZaloSession>(), Thread, ZaloThreadType.User, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Mute_Timed_SendsRemainingSeconds()
    {
        this.Claim(this.Row(ConversationMarkerKind.Mute, enabled: true, until: _time.GetUtcNow().AddHours(1)));
        await this.RunAsync();
        await _api.Received(1).SetMutedAsync(Arg.Any<ZaloSession>(), Thread, ZaloThreadType.User, true, 3600, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Mute_Forever_SendsMinusOne()
    {
        this.Claim(this.Row(ConversationMarkerKind.Mute, enabled: true, until: ConversationMarkerPolicy.MuteForever));
        await this.RunAsync();
        await _api.Received(1).SetMutedAsync(Arg.Any<ZaloSession>(), Thread, ZaloThreadType.User, true, -1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unmute_CallsWithMuteFalse()
    {
        this.Claim(this.Row(ConversationMarkerKind.Mute, enabled: false));
        await this.RunAsync();
        await _api.Received(1).SetMutedAsync(Arg.Any<ZaloSession>(), Thread, ZaloThreadType.User, false, -1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MuteOnWithoutUntil_InconsistentRow_RevertedWithoutCall()
    {
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Mute, enabled: true);
        this.Claim(row);
        await this.RunAsync();
        await _pushes.Received(1).RevertMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Mute, row.IntentVersion, "invalid_intent", Arg.Any<CancellationToken>());
        await _api.DidNotReceiveWithAnyArgs().SetMutedAsync(default!, default!, default, default, default, default);
    }

    [Fact]
    public async Task ExpiredIntent_RevertedWithoutCall()
    {
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, enabled: true, createdAt: _time.GetUtcNow() - TimeSpan.FromHours(25));
        this.Claim(row);
        await this.RunAsync();
        await _pushes.Received(1).RevertMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, "intent_expired", Arg.Any<CancellationToken>());
        await _api.DidNotReceiveWithAnyArgs().SetPinnedAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task DisabledAccount_AllRowsReverted_AccountSuperseded()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, ChannelAccountState.Disabled));
        ConversationMarkerPush a = this.Row(ConversationMarkerKind.Pin, true);
        ConversationMarkerPush b = this.Row(ConversationMarkerKind.ManualUnread, true);
        this.Claim(a, b);
        await this.RunAsync();
        await _pushes.Received(2).RevertMarkerPushAsync(_organization, Arg.Any<Guid>(), Arg.Any<ConversationMarkerKind>(), Arg.Any<long>(), "account_superseded", Arg.Any<CancellationToken>());
        await _api.DidNotReceiveWithAnyArgs().SetPinnedAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task MissingAccount_RowsReverted()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns((ChannelAccountRecord?)null);
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        await _pushes.Received(1).RevertMarkerPushAsync(_organization, Arg.Any<Guid>(), ConversationMarkerKind.Pin, Arg.Any<long>(), "account_superseded", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UidChanged_RowReverted_AccountSuperseded()
    {
        this.Claim(this.Row(ConversationMarkerKind.Pin, true, ownerUid: "uid-other"));
        await this.RunAsync();
        await _pushes.Received(1).RevertMarkerPushAsync(_organization, Arg.Any<Guid>(), ConversationMarkerKind.Pin, Arg.Any<long>(), "account_superseded", Arg.Any<CancellationToken>());
        await _api.DidNotReceiveWithAnyArgs().SetPinnedAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task NoLiveSession_ReleasedForOneMinute_NoAttemptConsumed()
    {
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, true);
        this.Claim(row);
        await this.RunAsync();
        await _pushes.Received(1).ReleaseMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, _time.GetUtcNow().AddMinutes(1), Arg.Any<CancellationToken>());
        await _pushes.DidNotReceiveWithAnyArgs().FailMarkerPushAsync(default, default, default, default, default!, default, default);
    }

    [Fact]
    public async Task AccountNotActive_ReleasedWithoutCall()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, ChannelAccountState.NeedsRelogin));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).ReleaseMarkerPushAsync(default, default, default, default, default, default);
        await _api.DidNotReceiveWithAnyArgs().SetPinnedAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task ApiError_FailsWithRetryDelay_AttemptsRecorded()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("boom", 5)));
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, true);
        this.Claim(row);
        await this.RunAsync();
        await _pushes.Received(1).FailMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, "api_error", _time.GetUtcNow().Add(ConversationMarkerPolicy.RetryDelay(1)), Arg.Any<CancellationToken>());
        await _pushes.DidNotReceiveWithAnyArgs().CompleteMarkerPushAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task TransportFailure_FailsWithTransportCode()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new IOException("reset")));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).FailMarkerPushAsync(default, default, default, default, "transport", default, default);
    }

    [Fact]
    public async Task LastAttempt_Failure_RevertsInsteadOfFailing()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new HttpRequestException("x")));
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, true, attempts: ConversationMarkerPolicy.MaxAttempts - 1);
        this.Claim(row);
        await this.RunAsync();
        await _pushes.Received(1).RevertMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, "transport", Arg.Any<CancellationToken>());
        await _pushes.DidNotReceiveWithAnyArgs().FailMarkerPushAsync(default, default, default, default, default!, default, default);
    }

    [Fact]
    public async Task HungCall_TimesOut_FailsWithTimeoutCode()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(call => Task.Delay(Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(4)));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).FailMarkerPushAsync(default, default, default, default, "timeout", default, default);
    }

    [Fact]
    public async Task RateLimit_ReleasesRemainingRows_NoAttemptConsumed_PausesAccount()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("too many requests", 429)));
        ConversationMarkerPush first = this.Row(ConversationMarkerKind.Pin, true, createdAt: _time.GetUtcNow().AddMinutes(-2));
        ConversationMarkerPush second = this.Row(ConversationMarkerKind.ManualUnread, true, createdAt: _time.GetUtcNow().AddMinutes(-1));
        this.Claim(first, second);
        await this.RunAsync();
        DateTimeOffset until = _time.GetUtcNow().Add(ConversationMarkerPolicy.BlockBackoffStart);
        await _pushes.Received(1).ReleaseMarkerPushAsync(_organization, first.ConversationId, ConversationMarkerKind.Pin, first.IntentVersion, until, Arg.Any<CancellationToken>());
        await _pushes.Received(1).ReleaseMarkerPushAsync(_organization, second.ConversationId, ConversationMarkerKind.ManualUnread, second.IntentVersion, until, Arg.Any<CancellationToken>());
        await _pushes.DidNotReceiveWithAnyArgs().FailMarkerPushAsync(default, default, default, default, default!, default, default);
        await _api.DidNotReceiveWithAnyArgs().SetUnreadMarkAsync(default!, default!, default, default, default);

        // While the block window is open nothing is called.
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        _api.ClearReceivedCalls();
        await this.RunAsync();
        await _api.DidNotReceiveWithAnyArgs().SetPinnedAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task HttpTooManyRequests_IsTreatedAsBlock()
    {
        _ = _api.SetUnreadMarkAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new HttpRequestException("x", null, HttpStatusCode.TooManyRequests)));
        this.Claim(this.Row(ConversationMarkerKind.ManualUnread, true));
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).ReleaseMarkerPushAsync(default, default, default, default, default, default);
        await _pushes.DidNotReceiveWithAnyArgs().FailMarkerPushAsync(default, default, default, default, default!, default, default);
    }

    [Fact]
    public async Task HttpTextWithStatus_IsBlock_ButABare429InTheMessageIsNot()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("HTTP 429 Too Many Requests", null)));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).ReleaseMarkerPushAsync(default, default, default, default, default, default);

        _time.Advance(TimeSpan.FromHours(1));
        _pushes.ClearReceivedCalls();
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("job 14290 failed", null)));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).FailMarkerPushAsync(default, default, default, default, "api_error", default, default);
        await _pushes.DidNotReceiveWithAnyArgs().ReleaseMarkerPushAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task OneFailingRow_DoesNotStopTheRest()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("nope", 7)));
        ConversationMarkerPush pin = this.Row(ConversationMarkerKind.Pin, true, createdAt: _time.GetUtcNow().AddMinutes(-2));
        ConversationMarkerPush unread = this.Row(ConversationMarkerKind.ManualUnread, true, createdAt: _time.GetUtcNow().AddMinutes(-1));
        this.Claim(pin, unread);
        await this.RunAsync();
        await _pushes.ReceivedWithAnyArgs(1).FailMarkerPushAsync(default, default, default, default, default!, default, default);
        await _pushes.Received(1).CompleteMarkerPushAsync(_organization, unread.ConversationId, ConversationMarkerKind.ManualUnread, unread.IntentVersion, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Calls_AreSpaced_OldestFirst()
    {
        ConversationMarkerPush older = this.Row(ConversationMarkerKind.Pin, true, createdAt: _time.GetUtcNow().AddMinutes(-2));
        ConversationMarkerPush newer = this.Row(ConversationMarkerKind.ManualUnread, true, createdAt: _time.GetUtcNow().AddMinutes(-1));
        this.Claim(newer, older);
        DateTimeOffset start = _time.GetUtcNow();
        await this.RunAsync();
        Assert.True(_time.GetUtcNow() - start >= ConversationMarkerPolicy.CallSpacing);
        Received.InOrder(() =>
        {
            _ = _pushes.CompleteMarkerPushAsync(_organization, older.ConversationId, ConversationMarkerKind.Pin, older.IntentVersion, Arg.Any<CancellationToken>());
            _ = _pushes.CompleteMarkerPushAsync(_organization, newer.ConversationId, ConversationMarkerKind.ManualUnread, newer.IntentVersion, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Logs_NeverContainThreadIdUidOrDigitRuns()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("fail " + Thread, 5)));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true), this.Row(ConversationMarkerKind.ManualUnread, true));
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
    public async Task CallerCancellation_DuringCall_Propagates_RowStaysClaimed()
    {
        using CancellationTokenSource cts = new();
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(async _ =>
        {
            await cts.CancelAsync().ConfigureAwait(false);
            throw new OperationCanceledException(cts.Token);
        });
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _flusher.ProcessAccountAsync(_organization, _account, cts.Token));
        await _api.ReceivedWithAnyArgs(1).SetPinnedAsync(default!, default!, default, default, default);
        await _pushes.DidNotReceiveWithAnyArgs().CompleteMarkerPushAsync(default, default, default, default, default);
        await _pushes.DidNotReceiveWithAnyArgs().FailMarkerPushAsync(default, default, default, default, default!, default, default);
        await _pushes.DidNotReceiveWithAnyArgs().ReleaseMarkerPushAsync(default, default, default, default, default, default);
        await _pushes.DidNotReceiveWithAnyArgs().RevertMarkerPushAsync(default, default, default, default, default!, default);
    }

    [Fact]
    public async Task Flush_SecondConsecutiveBlock_PausesForFourMinutes_CappedAtThirty()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("too many requests", 429)));
        foreach (int minutes in new[] { 2, 4, 8, 16, 30, 30 })
        {
            ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, true);
            this.Claim(row);
            await _flusher.ProcessAccountAsync(_organization, _account, CancellationToken.None);
            await _pushes.Received(1).ReleaseMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, _time.GetUtcNow().AddMinutes(minutes), Arg.Any<CancellationToken>());
            _pushes.ClearReceivedCalls();
            _time.Advance(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public async Task Flush_AfterSuccess_ResetsBlockCounter()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(
            Task.FromException(new ZaloApiException("too many requests", 429)),
            Task.FromException(new ZaloApiException("too many requests", 429)),
            Task.CompletedTask,
            Task.FromException(new ZaloApiException("too many requests", 429)));

        // Two blocks: 2 min, then 4 min.
        await this.BlockOnceAsync(2);
        await this.BlockOnceAsync(4);

        // A success clears the counter.
        ConversationMarkerPush ok = this.Row(ConversationMarkerKind.Pin, true);
        this.Claim(ok);
        await _flusher.ProcessAccountAsync(_organization, _account, CancellationToken.None);
        await _pushes.Received(1).CompleteMarkerPushAsync(_organization, ok.ConversationId, ConversationMarkerKind.Pin, ok.IntentVersion, Arg.Any<CancellationToken>());
        _pushes.ClearReceivedCalls();

        // The next block is back to 2 minutes.
        await this.BlockOnceAsync(2);
    }

    [Fact]
    public async Task Flush_CompleteIsGuardedByTheClaimedIntentVersion()
    {
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, true) with { IntentVersion = 3 };
        this.Claim(row);
        await this.RunAsync();
        await _pushes.Received(1).CompleteMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, 3, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProviderMessage_NeverReachesTheStoreArguments()
    {
        _ = _api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(Task.FromException(new ZaloApiException("fail " + Thread + " " + Uid, 5)));
        this.Claim(this.Row(ConversationMarkerKind.Pin, true));
        await this.RunAsync();
        string[] closedSet = ["api_error", "transport", "timeout", "intent_expired", "invalid_intent", "group_not_supported", "account_superseded"];
        int strings = 0;
        foreach (NSubstitute.Core.ICall call in _pushes.ReceivedCalls())
        {
            foreach (string text in call.GetArguments().OfType<string>())
            {
                strings++;
                Assert.Contains(text, closedSet);
            }
        }

        Assert.True(strings > 0);
    }

    // One claimed row hits a throttle; the account is released until now + minutes, then the window is let to pass.
    private async Task BlockOnceAsync(int minutes)
    {
        ConversationMarkerPush row = this.Row(ConversationMarkerKind.Pin, true);
        this.Claim(row);
        await _flusher.ProcessAccountAsync(_organization, _account, CancellationToken.None).ConfigureAwait(false);
        await _pushes.Received(1).ReleaseMarkerPushAsync(_organization, row.ConversationId, ConversationMarkerKind.Pin, row.IntentVersion, _time.GetUtcNow().AddMinutes(minutes), Arg.Any<CancellationToken>()).ConfigureAwait(false);
        _pushes.ClearReceivedCalls();
        _time.Advance(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(1));
    }

    private ConversationMarkerPush Row(
        ConversationMarkerKind kind,
        bool enabled,
        DateTimeOffset? until = null,
        ChannelConversationKind conversationKind = ChannelConversationKind.Direct,
        string ownerUid = Uid,
        int attempts = 0,
        DateTimeOffset? createdAt = null)
        => new()
        {
            OrganizationId = _organization,
            ConversationId = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            Kind = kind,
            OwnerProviderUid = ownerUid,
            ProviderThreadId = Thread,
            ConversationKind = conversationKind,
            DesiredEnabled = enabled,
            DesiredUntil = until,
            IntentVersion = 1,
            Attempts = attempts,
            CreatedAt = createdAt ?? _time.GetUtcNow().AddMinutes(-1),
        };

    private void Claim(params ConversationMarkerPush[] rows)
        => _ = _pushes.ClaimDueMarkerPushesAsync(_organization, _account, ConversationMarkerPolicy.ClaimLimit, Arg.Any<CancellationToken>()).Returns(rows);

    // Runs one pass while advancing the fake clock, so the call spacing and the call timeout elapse.
    private async Task RunAsync()
    {
        Task pass = _flusher.ProcessAccountAsync(_organization, _account, CancellationToken.None);
        for (int i = 0; i < 200 && !pass.IsCompleted; i++)
        {
            await Task.Delay(1).ConfigureAwait(false);
            _time.Advance(TimeSpan.FromSeconds(1));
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

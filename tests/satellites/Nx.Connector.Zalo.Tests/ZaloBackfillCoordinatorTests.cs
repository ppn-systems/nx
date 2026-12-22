// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloBackfillCoordinatorTests : IAsyncDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);
    private static readonly DateTimeOffset s_start = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_start);
    private readonly ConcurrentQueue<string> _handled = new();
    private readonly ZaloBackfillCoordinator _coordinator;
    private readonly ConcurrentQueue<string> _groupFetches = new();
    private readonly RecordingLogger _logger = new();
    private Func<string, int, Task<IReadOnlyList<ZaloHistoryMessage>>> _fetchGroup;
    private int _fetches;
    private int _depth;
    private int _depthChecks;
    private Func<int, Task<IReadOnlyList<ZaloHistoryMessage>>> _fetch;
    private Func<ZaloMessageEvent, Task<InboundOutcome>> _handle = static _ => Task.FromResult(InboundOutcome.Enqueued);

    public ZaloBackfillCoordinatorTests()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(History(2));
        _fetchGroup = static (_, _) => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        _coordinator = new ZaloBackfillCoordinator(
            Guid.CreateVersion7(),
            ct => this.FetchAsync(),
            async (e, ct) =>
            {
                _handled.Enqueue(e.MsgId);
                return await _handle(e).ConfigureAwait(false);
            },
            () =>
            {
                _ = Interlocked.Increment(ref _depthChecks);
                return Volatile.Read(ref _depth);
            },
            _time,
            _logger,
            (g, ct) =>
            {
                _groupFetches.Enqueue(g);
                return _fetchGroup(g, _groupFetches.Count);
            });
    }

    public ValueTask DisposeAsync() => _coordinator.DisposeAsync();

    [Fact]
    public async Task Request_RunsOnePass_AndFeedsEveryEntryThroughHandle()
    {
        Assert.True(_coordinator.Request(ZaloBackfillTrigger.Login));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(1, _fetches);
        Assert.Equal(["m000", "m001"], [.. _handled]);
    }

    [Fact]
    public async Task Request_WhilePassRunning_IsCoalesced_AndFetchesOnce()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fetch = async _ =>
        {
            await gate.Task.ConfigureAwait(false);
            return History(1);
        };

        Assert.True(_coordinator.Request(ZaloBackfillTrigger.Login));
        await WaitForAsync(() => _fetches == 1).ConfigureAwait(true);
        Assert.False(_coordinator.Request(ZaloBackfillTrigger.Reconnect));
        Assert.False(_coordinator.Request(ZaloBackfillTrigger.Reconnect));
        gate.SetResult();
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(1, _fetches);
    }

    [Fact]
    public async Task Request_AfterPassCompleted_RunsAnotherPass()
    {
        Assert.True(_coordinator.Request(ZaloBackfillTrigger.Login));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.True(_coordinator.Request(ZaloBackfillTrigger.Reconnect));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(2, _fetches);
    }

    [Fact]
    public async Task Pass_SkipsEntriesAtOrBeforeWatermark_SetByNoteStored()
    {
        _coordinator.NoteStored("thread-1", Ms(TimeSpan.FromHours(1)) + 1);
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(
            [Entry("old", 0), Entry("edge", 1), Entry("new", 2)]);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(["new"], [.. _handled]);
    }

    [Fact]
    public async Task Pass_AdvancesWatermark_OnEnqueuedDuplicateAndSkipped_NotOnException()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(
            [Entry("enq", 0), Entry("dup", 1), Entry("skip", 2), Entry("boom", 3, "thread-2")]);
        _handle = e => e.MsgId switch
        {
            "enq" => Task.FromResult(InboundOutcome.Enqueued),
            "dup" => Task.FromResult(InboundOutcome.Duplicate),
            "skip" => Task.FromResult(InboundOutcome.SkippedHistory),
            _ => throw new InvalidOperationException("write failed"),
        };

        _ = _coordinator.Request(ZaloBackfillTrigger.Login);
        await this.PassEndsAsync().ConfigureAwait(true);
        _handled.Clear();
        _handle = static _ => Task.FromResult(InboundOutcome.Enqueued);
        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(["boom"], [.. _handled]);
    }

    [Fact]
    public async Task Pass_HandlesAtMost200Entries_WhenHistoryHas500()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(History(500));

        _ = _coordinator.Request(ZaloBackfillTrigger.Login);
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(200, _handled.Count);
    }

    [Fact]
    public async Task Pass_DefersWhileLiveQueueIsDeep_ThenRunsWhenItDrains()
    {
        Volatile.Write(ref _depth, 600);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        Assert.Equal(0, _fetches);

        Volatile.Write(ref _depth, 10);
        _time.Advance(TimeSpan.FromSeconds(60));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(1, _fetches);
    }

    [Fact]
    public async Task Pass_GivesUpAfterFiveDeferrals()
    {
        Volatile.Write(ref _depth, 600);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        for (int i = 0; i < 5; i++)
        {
            int checks = i + 1;
            await WaitForAsync(() => Volatile.Read(ref _depthChecks) == checks && _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
            _time.Advance(TimeSpan.FromSeconds(60));
        }

        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(0, _fetches);
        Assert.True(_coordinator.Request(ZaloBackfillTrigger.Reconnect));
    }

    [Fact]
    public async Task Transient_RetriesOnceAfter60Seconds_ThenStops()
    {
        _fetch = _ => throw new TimeoutException();

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _fetches == 1 && _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(60));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(2, _fetches);
    }

    [Fact]
    public async Task Transient_ThenSuccess_Completes()
    {
        _fetch = n => n == 1 ? throw new TimeoutException() : Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(History(1));

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _fetches == 1 && _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(60));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(2, _fetches);
        Assert.Equal(["m000"], [.. _handled]);
    }

    [Fact]
    public async Task Blocked_BacksOffExponentially_2_4_8_16_30_30Minutes()
    {
        _fetch = _ => throw new ZaloApiException("blocked", 114);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        int[] expected = [2, 4, 8, 16, 30, 30];
        for (int i = 0; i < expected.Length; i++)
        {
            int attempt = i + 1;
            TimeSpan delay = TimeSpan.FromMinutes(expected[i]);
            await WaitForAsync(() => _fetches == attempt && _coordinator.PendingDelay == delay).ConfigureAwait(true);
            _time.Advance(delay);
        }

        await WaitForAsync(() => _fetches == 7).ConfigureAwait(true);
    }

    [Fact]
    public async Task Blocked_Success_ResetsBackoffToTwoMinutes()
    {
        bool succeed = false;
        _fetch = _ => succeed ? Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(History(1)) : throw new ZaloApiException("blocked", null);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _fetches == 1 && _coordinator.PendingDelay == TimeSpan.FromMinutes(2)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(2));
        await WaitForAsync(() => _fetches == 2 && _coordinator.PendingDelay == TimeSpan.FromMinutes(4)).ConfigureAwait(true);
        succeed = true;
        _time.Advance(TimeSpan.FromMinutes(4));
        await this.PassEndsAsync().ConfigureAwait(true);

        succeed = false;
        Assert.True(_coordinator.Request(ZaloBackfillTrigger.Reconnect));
        await WaitForAsync(() => _fetches == 4 && _coordinator.PendingDelay == TimeSpan.FromMinutes(2)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Request_DuringBackoff_IsCoalesced_AndDoesNotShortenTheWait()
    {
        _fetch = _ => throw new ZaloApiException("blocked", 114);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _fetches == 1 && _coordinator.PendingDelay == TimeSpan.FromMinutes(2)).ConfigureAwait(true);

        Assert.False(_coordinator.Request(ZaloBackfillTrigger.Reconnect));
        _time.Advance(TimeSpan.FromMinutes(1));
        await Task.Yield();

        Assert.Equal(1, _fetches);
        Assert.Equal(TimeSpan.FromMinutes(2), _coordinator.PendingDelay);
        _time.Advance(TimeSpan.FromMinutes(1));
        await WaitForAsync(() => _fetches == 2).ConfigureAwait(true);
    }

    [Fact]
    public async Task Dispose_CancelsPendingWait_AndEndsThePass()
    {
        _fetch = _ => throw new ZaloApiException("blocked", 114);
        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _coordinator.PendingDelay == TimeSpan.FromMinutes(2)).ConfigureAwait(true);

        await _coordinator.DisposeAsync().AsTask().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Null(_coordinator.Current);
        Assert.Null(_coordinator.PendingDelay);
        Assert.Equal(1, _fetches);
    }

    [Fact]
    public async Task Request_AfterDispose_ReturnsFalse()
    {
        await _coordinator.DisposeAsync().ConfigureAwait(true);

        Assert.False(_coordinator.Request(ZaloBackfillTrigger.Login));
        Assert.Equal(0, _fetches);
    }

    [Fact]
    public async Task Request_RacingDispose_NeverThrowsAndReleasesTheSlot()
    {
        for (int i = 0; i < 200; i++)
        {
            RecordingLogger logger = new();
#pragma warning disable CA2000 // Disposed by the racing dispose task below; that disposal is the subject of the test.
            ZaloBackfillCoordinator racer = new(
                Guid.CreateVersion7(),
                _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]),
                static (_, _) => Task.FromResult(InboundOutcome.Enqueued),
                static () => 0,
                new FakeTimeProvider(s_start),
                logger,
                static (_, _) => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]));
#pragma warning restore CA2000
            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task request = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                _ = racer.Request(ZaloBackfillTrigger.Login);
            });
            Task dispose = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                await racer.DisposeAsync().ConfigureAwait(false);
            });
            gate.SetResult();
            await Task.WhenAll(request, dispose).WaitAsync(s_wait).ConfigureAwait(true);

            Task? current = racer.Current;
            if (current is not null)
            {
                await current.WaitAsync(s_wait).ConfigureAwait(true);
            }

            Assert.Equal(0, logger.ErrorCount);
            Assert.False(racer.Request(ZaloBackfillTrigger.Login));
            Assert.Equal(0, logger.ErrorCount);
        }
    }

    [Fact]
    public async Task GroupPhase_FetchesOnlyTrackedGroups_NewestActivityFirst_CappedAtTen()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        for (int i = 1; i <= 12; i++)
        {
            _coordinator.NoteGroupActivity("g" + i.ToString(CultureInfo.InvariantCulture), 1000 + i);
        }

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["g12", "g11", "g10", "g9", "g8", "g7", "g6", "g5", "g4", "g3"], [.. _groupFetches]);
        Assert.DoesNotContain("never-noted", _groupFetches);
    }

    [Fact]
    public async Task GroupPhase_SpacesCallsByTwoSeconds()
    {
        _coordinator.NoteGroupActivity("g1", 2000);
        _coordinator.NoteGroupActivity("g2", 1000);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _groupFetches.Count == 1 && _coordinator.PendingDelay == TimeSpan.FromSeconds(2)).ConfigureAwait(true);
        _ = Assert.Single(_groupFetches);
        _time.Advance(TimeSpan.FromSeconds(2));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(["g1", "g2"], [.. _groupFetches]);
    }

    [Fact]
    public async Task GroupPhase_DuplicateOutcome_IsCountedAndNotReHandled()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        _fetchGroup = (_, _) => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([Entry("gm1", 0, "g1", true)]);
        _handle = static _ => Task.FromResult(InboundOutcome.Duplicate);
        _coordinator.NoteGroupActivity("g1", 5);

        _ = _coordinator.Request(ZaloBackfillTrigger.Login);
        await this.DrivePassAsync().ConfigureAwait(true);
        Assert.Equal(["gm1"], [.. _handled]);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["gm1"], [.. _handled]);
        Assert.Equal(2, _groupFetches.Count);
    }

    [Fact]
    public async Task GroupPhase_429_BacksOffTwoMinutes_ThenRetriesOnce_ThenEndsPhase()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        _fetchGroup = static (_, _) => throw new System.Net.Http.HttpRequestException("x", null, System.Net.HttpStatusCode.TooManyRequests);
        _coordinator.NoteGroupActivity("g1", 2000);
        _coordinator.NoteGroupActivity("g2", 1000);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _groupFetches.Count == 1 && _coordinator.PendingDelay == TimeSpan.FromMinutes(2)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(2));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(["g1", "g1"], [.. _groupFetches]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GroupPhase_Forbidden403AndPlainZaloApiException_DoNotBackOff_SkipGroupOnly(bool http403)
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        _fetchGroup = (_, _) => http403
            ? throw new System.Net.Http.HttpRequestException("x", null, System.Net.HttpStatusCode.Forbidden)
            : throw new ZaloApiException("blocked", 114);
        _coordinator.NoteGroupActivity("g1", 2000);
        _coordinator.NoteGroupActivity("g2", 1000);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["g1", "g2"], [.. _groupFetches]);
    }

    [Fact]
    public async Task Pass_LogsNeverCarryThreadSenderOrContent()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([Entry("secret-msg", 0, "secret-thread")]);
        _fetchGroup = (_, n) => n == 1
            ? throw new System.Net.Http.HttpRequestException("busy", null, System.Net.HttpStatusCode.TooManyRequests)
            : Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([Entry("secret-group-msg", 0, "secret-group", true)]);
        _coordinator.NoteGroupActivity("secret-group", 1);
        Volatile.Write(ref _depth, 600);

        // First pass: deferred by a deep live queue, then the group call is refused once and backed off.
        _ = _coordinator.Request(ZaloBackfillTrigger.Login);
        await WaitForAsync(() => _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        Volatile.Write(ref _depth, 0);
        _time.Advance(TimeSpan.FromSeconds(60));
        await WaitForAsync(() => _coordinator.PendingDelay is not null && _logger.Lines.Any(static l => l.Contains("backing off", StringComparison.Ordinal))).ConfigureAwait(true);
        _time.Advance(_coordinator.PendingDelay!.Value);
        await this.PassEndsAsync().ConfigureAwait(true);

        // Second pass: the inbound write fails, which ends the pass.
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([Entry("secret-boom", 5, "secret-thread")]);
        _handle = static _ => throw new InvalidOperationException("write failed");
        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["secret-msg", "secret-group-msg", "secret-boom"], [.. _handled]);
        foreach (string expected in new[] { "deferred", "backing off", "failed; it is retried" })
        {
            Assert.Contains(_logger.Lines, l => l.Contains(expected, StringComparison.Ordinal));
        }

        foreach (string line in _logger.Lines)
        {
            foreach (string sensitive in new[] { "secret", "peer-1", "Peer", "xin chào" })
            {
                Assert.DoesNotContain(sensitive, line, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task GroupPhase_OtherFailure_SkipsGroup_ContinuesWithNext()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        _fetchGroup = (g, _) => g == "g1"
            ? throw new TimeoutException()
            : Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([Entry("gm2", 0, "g2", true)]);
        _coordinator.NoteGroupActivity("g1", 2000);
        _coordinator.NoteGroupActivity("g2", 1000);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["g1", "g2"], [.. _groupFetches]);
        Assert.Equal(["gm2"], [.. _handled]);
    }

    [Fact]
    public async Task GroupPhase_DeepLiveQueue_DefersBeforeEachFetch()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        _coordinator.NoteGroupActivity("g1", 2000);
        _coordinator.NoteGroupActivity("g2", 1000);
        _fetchGroup = (_, n) =>
        {
            if (n == 1)
            {
                Volatile.Write(ref _depth, 600);
            }

            return Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        };

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _groupFetches.Count == 1 && _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        _ = Assert.Single(_groupFetches);
        Volatile.Write(ref _depth, 0);
        _time.Advance(TimeSpan.FromSeconds(60));
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["g1", "g2"], [.. _groupFetches]);
    }

    [Fact]
    public async Task GroupPhase_NotRunWhenDirectPhaseFails()
    {
        _fetch = _ => throw new TimeoutException();
        _coordinator.NoteGroupActivity("g1", 2000);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await WaitForAsync(() => _fetches == 1 && _coordinator.PendingDelay == TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(60));
        await this.PassEndsAsync().ConfigureAwait(true);

        Assert.Equal(2, _fetches);
        Assert.Empty(_groupFetches);
    }

    [Fact]
    public async Task GroupPhase_EmptyGroupHistory_HandlesNothingAndKeepsDirectResult()
    {
        _coordinator.NoteGroupActivity("g1", 2000);

        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.Equal(["g1"], [.. _groupFetches]);
        Assert.Equal(["m000", "m001"], [.. _handled]);
    }

    [Fact]
    public void Constructor_NullGroupFetch_Throws()
        => _ = Assert.Throws<ArgumentNullException>(() => new ZaloBackfillCoordinator(
            Guid.CreateVersion7(),
            static _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]),
            static (_, _) => Task.FromResult(InboundOutcome.Enqueued),
            static () => 0,
            _time,
            NullLogger.Instance,
            null!));

    [Fact]
    public async Task NoteGroupActivity_BoundedAtSixtyFourGroups_EvictsOldest()
    {
        _fetch = _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]);
        for (int i = 1; i <= 70; i++)
        {
            _coordinator.NoteGroupActivity("g" + i.ToString(CultureInfo.InvariantCulture), 1000 + i);
        }

        // Evicted groups (g1..g6) are no longer tracked: re-noting g1 as the oldest entry is the only way it returns.
        _coordinator.NoteGroupActivity("g1", 10);
        _ = _coordinator.Request(ZaloBackfillTrigger.Reconnect);
        await this.DrivePassAsync().ConfigureAwait(true);

        Assert.DoesNotContain("g1", _groupFetches);
        Assert.Equal("g70", _groupFetches.First());
    }

    // Advances the fake clock whenever the pass waits, until it ends.
    private async Task DrivePassAsync()
    {
        async Task Loop()
        {
            while (_coordinator.Current is { IsCompleted: false })
            {
                if (_coordinator.PendingDelay is { } delay)
                {
                    _time.Advance(delay);
                }

                await Task.Yield();
            }
        }

        await Loop().WaitAsync(s_wait).ConfigureAwait(false);
    }

    private static long Ms(TimeSpan ago) => (s_start - ago).ToUnixTimeMilliseconds();

    // Entries sit one hour back, one millisecond apart, so they are inside the 72 h lookback.
    private static ZaloHistoryMessage Entry(string id, int offsetMs, string thread = "thread-1", bool group = false)
        => ZaloBackfillPolicyTests.Entry(id, Ms(TimeSpan.FromHours(1)) + offsetMs, thread, group);

    private static IReadOnlyList<ZaloHistoryMessage> History(int count)
        => [.. Enumerable.Range(0, count).Select(static i => Entry("m" + i.ToString("D3", CultureInfo.InvariantCulture), i))];

    private static async Task WaitForAsync(Func<bool> condition)
    {
        async Task Loop()
        {
            while (!condition())
            {
                await Task.Yield();
            }
        }

        await Loop().WaitAsync(s_wait).ConfigureAwait(false);
    }

    private Task<IReadOnlyList<ZaloHistoryMessage>> FetchAsync()
    {
        int n = Interlocked.Increment(ref _fetches);
        return _fetch(n);
    }

    private Task PassEndsAsync()
        => WaitForAsync(() => _coordinator.Current is not { IsCompleted: false });

    private sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger
    {
        private int _errors;

        public int ErrorCount => Volatile.Read(ref _errors);

        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            this.Lines.Enqueue(formatter(state, exception) + exception);
            if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Error)
            {
                _ = Interlocked.Increment(ref _errors);
            }
        }
    }
}

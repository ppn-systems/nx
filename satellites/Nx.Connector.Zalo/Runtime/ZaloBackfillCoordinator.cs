// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Internal;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Why a backfill pass was requested.</summary>
internal enum ZaloBackfillTrigger
{
    /// <summary>The account just logged in with a QR session.</summary>
    Login,

    /// <summary>The listener came back after a disconnect.</summary>
    Reconnect,
}

/// <summary>
/// Runs at most one bounded history backfill pass per account at a time. A request made while a pass is running,
/// waiting or backing off is absorbed by that pass. Every entry is written only through the supplied inbound handler.
/// </summary>
internal sealed class ZaloBackfillCoordinator : IAsyncDisposable
{
    private readonly Guid _channelAccountId;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>> _fetchHistory;
    private readonly Func<ZaloMessageEvent, CancellationToken, Task<InboundOutcome>> _handle;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>>? _fetchGroupHistory;
    private readonly Func<int> _pendingLiveDepth;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, long> _watermarks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _groupActivity = new(StringComparer.Ordinal);
    private readonly Lock _groupGate = new();

    private int _disposed;
    private int _deferrals;
    private long _pendingDelayTicks = -1;
    private Task? _current;

    /// <summary>Creates a coordinator that runs the direct 1-1 pass only (no per-group history phase).</summary>
    public ZaloBackfillCoordinator(
        Guid channelAccountId,
        Func<CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>> fetchHistory,
        Func<ZaloMessageEvent, CancellationToken, Task<InboundOutcome>> handle,
        Func<int> pendingLiveDepth,
        TimeProvider time,
        ILogger logger)
        : this(channelAccountId, fetchHistory, handle, pendingLiveDepth, time, logger, fetchGroupHistory: null, groupPhase: false)
    {
    }

    /// <summary>Creates a coordinator that also fetches the history of groups seen live after the direct pass.</summary>
    public ZaloBackfillCoordinator(
        Guid channelAccountId,
        Func<CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>> fetchHistory,
        Func<ZaloMessageEvent, CancellationToken, Task<InboundOutcome>> handle,
        Func<int> pendingLiveDepth,
        TimeProvider time,
        ILogger logger,
        Func<string, CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>> fetchGroupHistory)
        : this(channelAccountId, fetchHistory, handle, pendingLiveDepth, time, logger, fetchGroupHistory, groupPhase: true)
    {
    }

    private ZaloBackfillCoordinator(
        Guid channelAccountId,
        Func<CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>> fetchHistory,
        Func<ZaloMessageEvent, CancellationToken, Task<InboundOutcome>> handle,
        Func<int> pendingLiveDepth,
        TimeProvider time,
        ILogger logger,
        Func<string, CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>>? fetchGroupHistory,
        bool groupPhase)
    {
        if (groupPhase)
        {
            ArgumentNullException.ThrowIfNull(fetchGroupHistory);
        }

        ArgumentNullException.ThrowIfNull(fetchHistory);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(pendingLiveDepth);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _channelAccountId = channelAccountId;
        _fetchHistory = fetchHistory;
        _handle = handle;
        _pendingLiveDepth = pendingLiveDepth;
        _time = time;
        _logger = logger;
        _fetchGroupHistory = fetchGroupHistory;
    }

    /// <summary>The in-flight pass, or <see langword="null"/> when idle (for tests).</summary>
    internal Task? Current => Volatile.Read(ref _current);

    /// <summary>The delay the pass is currently waiting on, or <see langword="null"/> (for tests).</summary>
    internal TimeSpan? PendingDelay
    {
        get
        {
            long ticks = Interlocked.Read(ref _pendingDelayTicks);
            return ticks < 0 ? null : TimeSpan.FromTicks(ticks);
        }
    }

    /// <summary>Starts a pass when none is in flight; returns <see langword="false"/> when the request was coalesced.</summary>
    public bool Request(ZaloBackfillTrigger trigger)
    {
        _ = trigger;
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        // Take the token before claiming the slot: a disposed source is a refusal, never a failure inside the pass task.
        CancellationToken token;
        try
        {
            token = _cts.Token;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        // Claiming the slot and publishing the pass task is one atomic step: a non-null Current means a pass is in flight.
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _current, done.Task, null) is not null)
        {
            return false;
        }

        // DisposeAsync sets the flag before reading the slot: either it sees this claim and awaits the pass, or we see the flag here.
        if (Volatile.Read(ref _disposed) != 0)
        {
            _ = Interlocked.CompareExchange(ref _current, null, done.Task);
            _ = done.TrySetResult();
            return false;
        }

        _ = Task.Run(() => this.RunPassAsync(done, token), CancellationToken.None);
        return true;
    }

    /// <summary>Records that a message of the thread up to this provider time (ms) is already stored.</summary>
    public void NoteStored(string threadId, long timestampMs)
    {
        if (string.IsNullOrEmpty(threadId) || timestampMs <= 0)
        {
            return;
        }

        _ = _watermarks.AddOrUpdate(threadId, timestampMs, (_, existing) => Math.Max(existing, timestampMs));
    }

    /// <summary>Records live activity of a group (provider time, ms); only tracked groups are fetched after a pass.</summary>
    public void NoteGroupActivity(string groupId, long timestampMs)
    {
        if (string.IsNullOrEmpty(groupId) || timestampMs <= 0)
        {
            return;
        }

        this.NoteStored(groupId, timestampMs);
        lock (_groupGate)
        {
            _groupActivity[groupId] = _groupActivity.TryGetValue(groupId, out long existing) ? Math.Max(existing, timestampMs) : timestampMs;
            while (_groupActivity.Count > ZaloBackfillPolicy.MaxTrackedGroups)
            {
                string? oldest = null;
                long oldestMs = long.MaxValue;
                foreach (KeyValuePair<string, long> pair in _groupActivity)
                {
                    if (pair.Value < oldestMs)
                    {
                        oldestMs = pair.Value;
                        oldest = pair.Key;
                    }
                }

                if (oldest is null || !_groupActivity.TryRemove(oldest, out _))
                {
                    break;
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);
        Task? pass = Volatile.Read(ref _current);
        if (pass is not null)
        {
            try
            {
                await pass.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancelled on dispose.
            }
        }

        _cts.Dispose();
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier of a background task: an unexpected failure ends this pass only; the next edge starts a new one.")]
    private async Task RunPassAsync(TaskCompletionSource done, CancellationToken ct)
    {
        try
        {
            await this.PassLoopAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Disposed: end silently.
        }
        catch (Exception ex)
        {
            _logger.BackfillFailed(ex, _channelAccountId);
        }
        finally
        {
            _ = Interlocked.Exchange(ref _pendingDelayTicks, -1);
            Volatile.Write(ref _current, null);
            _ = done.TrySetResult();
        }
    }

    private async Task PassLoopAsync(CancellationToken ct)
    {
        _deferrals = 0;
        bool transientRetried = false;
        TimeSpan? blockBackoff = null;
        while (true)
        {
            if (!await this.WaitForShallowQueueAsync(ct).ConfigureAwait(false))
            {
                return;
            }

            try
            {
                int enqueued = 0;
                int duplicates = 0;
                int skipped = 0;
                IReadOnlyList<ZaloHistoryMessage> history = await _fetchHistory(ct).ConfigureAwait(false);
                if (!await this.WaitForShallowQueueAsync(ct).ConfigureAwait(false))
                {
                    return;
                }

                foreach (ZaloHistoryMessage entry in ZaloBackfillPolicy.Select(history, _time.GetUtcNow(), this.WatermarkFor))
                {
                    InboundOutcome outcome = await _handle(ZaloInboundMapper.FromHistory(entry), ct).ConfigureAwait(false);
                    switch (outcome)
                    {
                        case InboundOutcome.Enqueued:
                            enqueued++;
                            this.NoteStored(entry.ThreadId, entry.Timestamp);
                            break;
                        case InboundOutcome.Duplicate:
                            duplicates++;
                            this.NoteStored(entry.ThreadId, entry.Timestamp);
                            break;
                        case InboundOutcome.SkippedHistory:
                            skipped++;
                            this.NoteStored(entry.ThreadId, entry.Timestamp);
                            break;
                        default:
                            break;
                    }
                }

                if (_fetchGroupHistory is not null)
                {
                    await this.RunGroupPhaseAsync(_fetchGroupHistory, blockBackoff, ct).ConfigureAwait(false);
                }

                _logger.BackfillCompleted(_channelAccountId, enqueued, duplicates, skipped);
                return;
            }
            catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException)
            {
                if (ZaloBackfillPolicy.Classify(ex) == ZaloBackfillFailure.Blocked)
                {
                    TimeSpan delay = ZaloBackfillPolicy.NextBlockBackoff(blockBackoff);
                    blockBackoff = delay;
                    _logger.BackfillBackedOff(_channelAccountId, (int)delay.TotalSeconds);
                    await this.WaitAsync(delay, ct).ConfigureAwait(false);
                    continue;
                }

                if (transientRetried)
                {
                    _logger.BackfillFailed(ex, _channelAccountId);
                    return;
                }

                transientRetried = true;
                await this.WaitAsync(ZaloBackfillPolicy.TransientRetryDelay, ct).ConfigureAwait(false);
            }
        }
    }

    // Fetches the history of the groups seen live, one at a time; failures never reach the direct pass result.
    private async Task RunGroupPhaseAsync(
        Func<string, CancellationToken, Task<IReadOnlyList<ZaloHistoryMessage>>> fetchGroupHistory,
        TimeSpan? blockBackoff,
        CancellationToken ct)
    {
        List<string> groups;
        lock (_groupGate)
        {
            groups = [.. _groupActivity
                .OrderByDescending(static p => p.Value)
                .ThenBy(static p => p.Key, StringComparer.Ordinal)
                .Take(ZaloBackfillPolicy.MaxGroupsPerPass)
                .Select(static p => p.Key)];
        }

        int attempted = 0;
        int failed = 0;
        int enqueued = 0;
        int duplicates = 0;
        int skipped = 0;
        foreach (string groupId in groups)
        {
            if (!await this.WaitForShallowQueueAsync(ct).ConfigureAwait(false))
            {
                break;
            }

            if (attempted > 0)
            {
                await this.WaitAsync(ZaloBackfillPolicy.GroupCallSpacing, ct).ConfigureAwait(false);
            }

            attempted++;
            bool retried = false;
            bool endPhase = false;
            while (true)
            {
                try
                {
                    IReadOnlyList<ZaloHistoryMessage> history = await fetchGroupHistory(groupId, ct).ConfigureAwait(false);
                    foreach (ZaloHistoryMessage entry in ZaloBackfillPolicy.SelectGroup(history, groupId, _time.GetUtcNow(), this.WatermarkFor))
                    {
                        InboundOutcome outcome = await _handle(ZaloInboundMapper.FromHistory(entry), ct).ConfigureAwait(false);
                        switch (outcome)
                        {
                            case InboundOutcome.Enqueued:
                                enqueued++;
                                this.NoteStored(entry.ThreadId, entry.Timestamp);
                                break;
                            case InboundOutcome.Duplicate:
                                duplicates++;
                                this.NoteStored(entry.ThreadId, entry.Timestamp);
                                break;
                            case InboundOutcome.SkippedHistory:
                                skipped++;
                                this.NoteStored(entry.ThreadId, entry.Timestamp);
                                break;
                            default:
                                break;
                        }
                    }

                    break;
                }
                catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException)
                {
                    if (!ZaloMarkerAccountThrottle.LooksLikeBlock(ex))
                    {
                        failed++;
                        break;
                    }

                    if (retried)
                    {
                        failed++;
                        endPhase = true;
                        break;
                    }

                    retried = true;
                    TimeSpan delay = ZaloBackfillPolicy.NextBlockBackoff(blockBackoff);
                    blockBackoff = delay;
                    _logger.BackfillBackedOff(_channelAccountId, (int)delay.TotalSeconds);
                    await this.WaitAsync(delay, ct).ConfigureAwait(false);
                }
            }

            if (endPhase)
            {
                break;
            }
        }

        if (attempted > 0)
        {
            _logger.BackfillGroupsCompleted(_channelAccountId, attempted, failed, enqueued, duplicates, skipped);
        }
    }

    // Waits while the live queue is deep; false once the deferral budget of the pass is spent.
    private async Task<bool> WaitForShallowQueueAsync(CancellationToken ct)
    {
        while (true)
        {
            int depth = _pendingLiveDepth();
            if (depth <= ZaloBackfillPolicy.DeepQueueThreshold)
            {
                return true;
            }

            if (_deferrals >= ZaloBackfillPolicy.MaxDeferrals)
            {
                return false;
            }

            _deferrals++;
            _logger.BackfillDeferred(_channelAccountId, depth, _deferrals);
            await this.WaitAsync(ZaloBackfillPolicy.TransientRetryDelay, ct).ConfigureAwait(false);
        }
    }

    private long WatermarkFor(string threadId)
        => _watermarks.TryGetValue(threadId, out long value) ? value : 0;

    private async Task WaitAsync(TimeSpan delay, CancellationToken ct)
    {
        // The timer exists once Task.Delay returns, so a published delay can always be fired by advancing the clock.
        Task wait = Task.Delay(delay, _time, ct);
        _ = Interlocked.Exchange(ref _pendingDelayTicks, delay.Ticks);
        try
        {
            await wait.ConfigureAwait(false);
        }
        finally
        {
            _ = Interlocked.Exchange(ref _pendingDelayTicks, -1);
        }
    }
}

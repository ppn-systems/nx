// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Domain.Identifiers;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>
/// Marks the messages that a recall event names. The original can still be on its way through the inbound events, so a live recall
/// that finds nothing is tried again after each of <see cref="s_retryDelays"/>, without holding up the caller, and then dropped.
/// A recall out of a history load is tried once, so that a load cannot fill the places of the live ones. Disposing ends every wait.
/// </summary>
internal sealed class ZaloRecallMarker : IAsyncDisposable
{
    /// <summary>The most recalls that may wait at once; a further one that finds nothing is dropped.</summary>
    internal const int MaxWaiting = 256;

    private static readonly TimeSpan[] s_retryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly IMessageStateStore _states;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<Recall, Task> _waiting = [];
    private bool _disposed;

    public ZaloRecallMarker(IMessageStateStore states, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _states = states;
        _time = time;
        _logger = logger;
    }

    /// <summary>How many recalls wait for a later try (for tests).</summary>
    internal int Waiting
    {
        get
        {
            lock (_gate)
            {
                return _waiting.Count;
            }
        }
    }

    /// <summary>
    /// Makes the first try for each message. When it finds nothing and <paramref name="mayWait"/> is set, the later tries run on
    /// their own.
    /// </summary>
    public async Task MarkAsync(OrganizationId organizationId, Guid channelAccountId, string? threadId, IReadOnlyList<string> messageIds, bool mayWait, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (string.IsNullOrEmpty(threadId) || messageIds.Count == 0)
        {
            _logger.RecallDropped(channelAccountId, "no_id");
            return;
        }

        foreach (string messageId in messageIds)
        {
            Recall recall = new(organizationId, channelAccountId, threadId, messageId);
            if (await this.TryMarkAsync(recall, ct).ConfigureAwait(false))
            {
                continue;
            }

            if (mayWait)
            {
                this.Wait(recall);
            }
            else
            {
                _logger.RecallDropped(channelAccountId, "not_found");
            }
        }
    }

    private void Wait(Recall recall)
    {
        lock (_gate)
        {
            // A replay of an event that already waits adds nothing.
            if (_disposed || _waiting.ContainsKey(recall))
            {
                return;
            }

            if (_waiting.Count >= MaxWaiting)
            {
                _logger.RecallDropped(recall.ChannelAccountId, "too_many_waiting");
                return;
            }

            // The retry reaches its first wait before this returns, and leaves the list only under this lock.
            _waiting[recall] = this.RetryAsync(recall, _stopping.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task[] waiting;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            waiting = [.. _waiting.Values];
        }

        await _stopping.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(waiting).ConfigureAwait(false);
        _stopping.Dispose();
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier of a background task that nobody awaits before shutdown.")]
    private async Task RetryAsync(Recall recall, CancellationToken ct)
    {
        try
        {
            foreach (TimeSpan delay in s_retryDelays)
            {
                await Task.Delay(delay, _time, ct).ConfigureAwait(false);
                if (await this.TryMarkAsync(recall, ct).ConfigureAwait(false))
                {
                    return;
                }
            }

            _logger.RecallDropped(recall.ChannelAccountId, "not_found");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown.
        }
        catch (Exception ex)
        {
            _logger.InboundFailed(ErrorDescription.Of(ex), recall.ChannelAccountId);
        }
        finally
        {
            lock (_gate)
            {
                _ = _waiting.Remove(recall);
            }
        }
    }

    // True when nothing is left to do. A write that failed counts as not found, so it is tried again.
    private async Task<bool> TryMarkAsync(Recall recall, CancellationToken ct)
    {
        try
        {
            RecallByProviderIdResult result = await _states
                .RecallByProviderIdAsync(recall.OrganizationId, recall.ChannelAccountId, recall.ThreadId, recall.MessageId, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
            return result != RecallByProviderIdResult.NotFound;
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            _logger.InboundFailed(ErrorDescription.Of(ex), recall.ChannelAccountId);
            return false;
        }
    }

    private readonly record struct Recall(OrganizationId OrganizationId, Guid ChannelAccountId, string ThreadId, string MessageId);
}

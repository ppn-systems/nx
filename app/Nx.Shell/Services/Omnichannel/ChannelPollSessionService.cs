// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Reads the results of a poll of a platform's group when a member asks, and puts each new state into the stored
/// message. It moves no cursor and asks for nothing by itself.
/// </summary>
internal sealed class ChannelPollSessionService
{
    /// <summary>How long the finish push is awaited before the read counts as failed: a stopped connector never answers.</summary>
    public static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(75);

    private const int MaxBufferedFinishes = 16;

    private readonly IChannelMessageSocketClient _socket;
    private readonly ILocalWorkspaceStore _store;
    private readonly TimeProvider _time;
    private readonly Action<Guid, Guid, ChannelPollItem> _changed;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, TaskCompletionSource<bool>> _waiters = [];
    private readonly List<ChannelPollReadFinishedSnapshot> _early = [];

    public ChannelPollSessionService(IChannelMessageSocketClient socket, ILocalWorkspaceStore store, TimeProvider time, Action<Guid, Guid, ChannelPollItem> changed)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(changed);
        _socket = socket;
        _store = store;
        _time = time;
        _changed = changed;
    }

    public async Task<ChannelPollRefresh> RefreshAsync(Guid roomId, Guid messageId, CancellationToken ct)
    {
        RefreshChannelPollOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.RefreshChannelPollAsync(roomId, messageId, ct),
            new RefreshChannelPollOutcome(OpStatus.Fault, Guid.Empty, null)).ConfigureAwait(false);

        if (outcome.Poll is { } poll)
        {
            await this.ApplyAsync(roomId, messageId, Map(poll)).ConfigureAwait(false);
        }

        return new ChannelPollRefresh(
            outcome.Status,
            outcome.IsOk && outcome.CommandId != Guid.Empty ? this.WaitAsync(outcome.CommandId) : null);
    }

    public void OnChanged(ChannelPollChangedSnapshot push)
    {
        ArgumentNullException.ThrowIfNull(push);
        _ = this.ApplyAsync(push.ConversationId, push.MessageId, Map(push.Poll));
    }

    public void OnFinished(ChannelPollReadFinishedSnapshot push)
    {
        ArgumentNullException.ThrowIfNull(push);
        TaskCompletionSource<bool>? waiter;
        lock (_gate)
        {
            if (!_waiters.Remove(push.CommandId, out waiter))
            {
                // The push can overtake the reply that names the command.
                _early.Add(push);
                if (_early.Count > MaxBufferedFinishes)
                {
                    _early.RemoveAt(0);
                }
            }
        }

        _ = waiter?.TrySetResult(push.Outcome == ChannelPollReadOutcome.Ok);
    }

    internal static ChannelPollItem Map(ChannelPollSnapshot poll) => new()
    {
        Options = [.. poll.Options.Select(static o => new ChannelPollOptionItem(o.Text, o.Votes, o.Chosen))],
        OptionsCut = poll.OptionsCut,
        Multiple = poll.Multiple,
        Anonymous = poll.Anonymous,
        ResultHidden = poll.ResultHidden,
        IsOwn = poll.IsOwn,
        IsClosed = poll.IsClosed,
        IsOutdated = poll.IsOutdated,
        ClosesAtUtc = At(poll.ClosesAtUnixMs),
        RefreshedAtUtc = At(poll.RefreshedAtUnixMs),
        Version = poll.Version,
    };

    private static DateTimeOffset? At(long unixMs) => unixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs) : null;

    private async Task ApplyAsync(Guid roomId, Guid messageId, ChannelPollItem poll)
    {
        try
        {
            await _store.UpdateChannelPollAsync(roomId, messageId, poll).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; the row on screen still follows.
        }

        _changed(roomId, messageId, poll);
    }

    private Task<bool> WaitAsync(Guid commandId)
    {
        TaskCompletionSource<bool> waiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            int early = _early.FindIndex(e => e.CommandId == commandId);
            if (early >= 0)
            {
                _ = waiter.TrySetResult(_early[early].Outcome == ChannelPollReadOutcome.Ok);
                _early.RemoveAt(early);
            }
            else
            {
                _waiters[commandId] = waiter;
            }
        }

        // Armed here, so that the time counts from the reply.
        CancellationTokenSource timer = new();
        Task delay = Task.Delay(FinishTimeout, _time, timer.Token);
        return this.FinishAsync(commandId, waiter.Task, delay, timer);
    }

    private async Task<bool> FinishAsync(Guid commandId, Task<bool> finished, Task delay, CancellationTokenSource timer)
    {
        using (timer)
        {
            _ = await Task.WhenAny(finished, delay).ConfigureAwait(false);
            await timer.CancelAsync().ConfigureAwait(false);
        }

        lock (_gate)
        {
            _ = _waiters.Remove(commandId);
        }

        return finished.IsCompletedSuccessfully && await finished.ConfigureAwait(false);
    }
}

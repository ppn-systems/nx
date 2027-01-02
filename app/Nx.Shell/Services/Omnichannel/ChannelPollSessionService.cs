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
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Reads the results of a poll of a platform's group and sends a vote, an end or a create when a member asks, and puts
/// each new state into the stored message. It moves no cursor and does nothing by itself: a request that changes
/// something is sent once, and after a lost reply only its state is asked for.
/// </summary>
internal sealed class ChannelPollSessionService : IChannelPollWorkspaceSession
{
    /// <summary>How long the finish push is awaited before the read counts as failed: a stopped connector never answers.</summary>
    public static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(75);

    private const int MaxBufferedFinishes = 16;

    /// <summary>How long the end of an act is awaited before its state is asked for: longer than the server keeps it pending.</summary>
    public static readonly TimeSpan ActTimeout = TimeSpan.FromSeconds(140);

    private readonly Dictionary<Guid, TaskCompletionSource<ChannelPollActionStatus?>> _acts = [];
    private readonly Dictionary<Guid, ChannelPollActionStatus> _earlyActs = [];

    private readonly IChannelMessageSocketClient _socket;
    private readonly ILocalWorkspaceStore _store;
    private readonly TimeProvider _time;
    private readonly Func<bool> _canRead;
    private readonly Func<bool> _canAct;
    private readonly Func<Guid, string?> _memberName;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, TaskCompletionSource<bool>> _waiters = [];
    private readonly List<ChannelPollReadFinishedSnapshot> _early = [];

    public ChannelPollSessionService(
        IChannelMessageSocketClient socket,
        ILocalWorkspaceStore store,
        TimeProvider time,
        Func<bool> canRead,
        Func<bool> canAct,
        Func<Guid, string?> memberName)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(canRead);
        ArgumentNullException.ThrowIfNull(canAct);
        ArgumentNullException.ThrowIfNull(memberName);
        _socket = socket;
        _store = store;
        _time = time;
        _canRead = canRead;
        _canAct = canAct;
        _memberName = memberName;
    }

    /// <inheritdoc />
    public event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged;

    /// <inheritdoc />
    public bool CanReadChannelPolls => _canRead();

    /// <inheritdoc />
    public bool CanActOnChannelPolls => _canAct();

    /// <inheritdoc />
    public string? ChannelPollMemberName(Guid memberId) => _memberName(memberId);

    /// <inheritdoc />
    public async Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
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

    /// <inheritdoc />
    public async Task<ChannelPollActResult> VoteChannelPollAsync(Guid roomId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default)
    {
        Guid request = Guid.CreateVersion7();
        VoteChannelPollOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => SocketCallGuard.RefusableAsync(
                () => _socket.VoteChannelPollAsync(request, roomId, messageId, version, positions, ct),
                static refused => new VoteChannelPollOutcome(refused, null)),
            new VoteChannelPollOutcome(OpStatus.Fault, null)).ConfigureAwait(false);
        if (outcome.Poll is { } poll)
        {
            await this.ApplyAsync(roomId, messageId, Map(poll)).ConfigureAwait(false);
        }

        return await this.OutcomeAsync(request, outcome.Status, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ChannelPollActResult> EndChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        Guid request = Guid.CreateVersion7();
        OpStatus status = await SocketCallGuard.StatusAsync(() => _socket.EndChannelPollAsync(request, roomId, messageId, ct)).ConfigureAwait(false);
        return await this.OutcomeAsync(request, status, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ChannelPollActResult> CreateChannelPollAsync(Guid roomId, NewChannelPoll poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        Guid request = Guid.CreateVersion7();
        OpStatus status = await SocketCallGuard
            .StatusAsync(() => _socket.CreateChannelPollAsync(request, roomId, poll.Question, poll.Options, poll.Multiple, poll.Anonymous, ct))
            .ConfigureAwait(false);
        return await this.OutcomeAsync(request, status, ct).ConfigureAwait(false);
    }

    public void OnActFinished(ChannelPollActionFinishedSnapshot push)
    {
        ArgumentNullException.ThrowIfNull(push);
        TaskCompletionSource<ChannelPollActionStatus?>? waiter;
        lock (_gate)
        {
            if (!_acts.TryGetValue(push.ClientRequestId, out waiter))
            {
                // The push can overtake the reply.
                if (_earlyActs.Count >= MaxBufferedFinishes)
                {
                    _earlyActs.Clear();
                }

                _earlyActs[push.ClientRequestId] = push.Outcome;
            }
        }

        _ = waiter?.TrySetResult(push.Outcome);
    }

    /// <summary>A push sent while the connection was down is gone: every awaited act is asked about.</summary>
    public void OnReconnected()
    {
        TaskCompletionSource<ChannelPollActionStatus?>[] waiting;
        lock (_gate)
        {
            waiting = [.. _acts.Values];
        }

        foreach (TaskCompletionSource<ChannelPollActionStatus?> waiter in waiting)
        {
            _ = waiter.TrySetResult(null);
        }
    }

    // What the answer to the one send means. A lost reply says nothing, so the state is asked for instead.
    private async Task<ChannelPollActResult> OutcomeAsync(Guid request, OpStatus sent, CancellationToken ct)
    {
        if (sent == OpStatus.Ok)
        {
            return await this.AwaitActAsync(request, ct).ConfigureAwait(false);
        }

        if (sent != OpStatus.Fault)
        {
            return sent == OpStatus.Stale ? ChannelPollActResult.Changed
                : sent == OpStatus.Conflict ? ChannelPollActResult.Busy
                : sent == OpStatus.RateLimited ? ChannelPollActResult.Limited
                : ChannelPollActResult.NotSent;
        }

        ChannelPollActionOutcome state = await this.AskAsync(request, ct).ConfigureAwait(false);
        if (state.Status == OpStatus.NotFound)
        {
            return ChannelPollActResult.NotSent;
        }

        if (state.Status != OpStatus.Ok)
        {
            return ChannelPollActResult.Unknown;
        }

        return state.ActionStatus == ChannelPollActionStatus.Pending
            ? await this.AwaitActAsync(request, ct).ConfigureAwait(false)
            : Result(state.ActionStatus);
    }

    private async Task<ChannelPollActResult> AwaitActAsync(Guid request, CancellationToken ct)
    {
        TaskCompletionSource<ChannelPollActionStatus?> waiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_earlyActs.Remove(request, out ChannelPollActionStatus early))
            {
                _ = waiter.TrySetResult(early);
            }
            else
            {
                _acts[request] = waiter;
            }
        }

        using (CancellationTokenSource timer = new())
        {
            _ = await Task.WhenAny(waiter.Task, Task.Delay(ActTimeout, _time, timer.Token)).ConfigureAwait(false);
            await timer.CancelAsync().ConfigureAwait(false);
        }

        lock (_gate)
        {
            _ = _acts.Remove(request);
        }

        if (waiter.Task.IsCompletedSuccessfully && await waiter.Task.ConfigureAwait(false) is { } pushed)
        {
            return Result(pushed);
        }

        ChannelPollActionOutcome state = await this.AskAsync(request, ct).ConfigureAwait(false);
        if (state.Status != OpStatus.Ok)
        {
            return ChannelPollActResult.Unknown;
        }

        // Asked after a reconnect while it is still on its way: go on waiting. After the full time it stays unknown.
        return state.ActionStatus == ChannelPollActionStatus.Pending && waiter.Task.IsCompleted
            ? await this.AwaitActAsync(request, ct).ConfigureAwait(false)
            : Result(state.ActionStatus);
    }

    private Task<ChannelPollActionOutcome> AskAsync(Guid request, CancellationToken ct)
        => SocketCallGuard.OutcomeAsync(
            () => _socket.GetChannelPollActionAsync(request, ct),
            new ChannelPollActionOutcome(OpStatus.Fault, default));

    private static ChannelPollActResult Result(ChannelPollActionStatus status) => status switch
    {
        ChannelPollActionStatus.Done => ChannelPollActResult.Done,
        ChannelPollActionStatus.Refused or ChannelPollActionStatus.Blocked => ChannelPollActResult.Refused,
        ChannelPollActionStatus.Changed => ChannelPollActResult.Changed,
        ChannelPollActionStatus.Expired or ChannelPollActionStatus.NotStarted => ChannelPollActResult.NotSent,
        ChannelPollActionStatus.Pending or ChannelPollActionStatus.Unknown or _ => ChannelPollActResult.Unknown,
    };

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
        CreatedByMemberId = poll.CreatedByMemberId,
        LastVoteMemberId = poll.LastVoteMemberId,
        LastVoteAtUtc = At(poll.LastVoteAtUnixMs),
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

        this.ChannelPollChanged?.Invoke(roomId, messageId, poll);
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

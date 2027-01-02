// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Recalls an agent-sent channel message and reports whether the recalled push confirmed it; the push, not this class, changes the row.</summary>
internal sealed class ChannelRecallSessionService : IChannelMessageRecallWorkspaceSession
{
    /// <summary>How long the recalled push is awaited after the server accepted the request.</summary>
    public static readonly TimeSpan ConfirmationWindow = TimeSpan.FromSeconds(30);

    private readonly IChannelMessageSocketClient _socket;
    private readonly ChannelRoomStore _rooms;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<bool>> _pending = new();

    public ChannelRecallSessionService(IChannelMessageSocketClient socket, ChannelRoomStore rooms, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(time);
        _socket = socket;
        _rooms = rooms;
        _time = time;
    }

    /// <summary>Sends the recall of <paramref name="messageId"/>; rooms of a platform without recall, oversee rooms and unknown rooms are refused without sending.</summary>
    public async Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        if (roomId == Guid.Empty
            || messageId == Guid.Empty
            || !_rooms.TryGet(roomId, out ConversationRoomItem? room)
            || room.ExternalChannel is not ChannelKind kind
            || ChannelCapabilitiesTable.For(kind).Recall is null
            || room.IsOverseeReadOnly
            || !GroupConversationPolicy.AllowsRecall(room))
        {
            return new ChannelRecallResult(OpStatus.Invalid, Task.FromResult(false));
        }

        // Registered before sending: the recalled push can overtake the reply.
        TaskCompletionSource<bool> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(messageId, tcs))
        {
            return new ChannelRecallResult(OpStatus.Conflict, Task.FromResult(false));
        }

        OpStatus status;
        try
        {
            status = await SocketCallGuard.RefusableAsync(() => _socket.RecallChannelMessageAsync(roomId, messageId, ct), static refused => refused).ConfigureAwait(false);
        }
        catch
        {
            // No answer: nothing waits for this recall any more, so the message can be recalled again.
            _ = _pending.TryRemove(messageId, out _);
            throw;
        }

        if (status != OpStatus.Ok)
        {
            _ = _pending.TryRemove(messageId, out _);
            return new ChannelRecallResult(status, Task.FromResult(false));
        }

        return new ChannelRecallResult(OpStatus.Ok, this.WaitAsync(messageId, tcs));
    }

    /// <summary>Confirms a pending recall when the pushed message is recalled.</summary>
    public void OnChannelMessage(Guid messageId, bool isRecalled)
    {
        if (isRecalled && _pending.TryGetValue(messageId, out TaskCompletionSource<bool>? tcs))
        {
            _ = tcs.TrySetResult(true);
        }
    }

    private async Task<bool> WaitAsync(Guid messageId, TaskCompletionSource<bool> tcs)
    {
        using CancellationTokenSource timerCts = new();
        _ = await Task.WhenAny(tcs.Task, Task.Delay(ConfirmationWindow, _time, timerCts.Token)).ConfigureAwait(false);
        await timerCts.CancelAsync().ConfigureAwait(false);
        _ = _pending.TryRemove(messageId, out _);
        return tcs.Task.IsCompletedSuccessfully && await tcs.Task.ConfigureAwait(false);
    }
}

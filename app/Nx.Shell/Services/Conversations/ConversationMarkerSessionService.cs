// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;

namespace Nx.Shell.Services.Conversations;

/// <summary>Sends pin, mute and manual-unread markers of omnichannel conversations and applies the pushed state to the stored rooms.</summary>
internal sealed class ConversationMarkerSessionService
{
    private readonly IConversationSocketClient _socket;
    private readonly ChannelRoomStore _channelRooms;
    private readonly TimeProvider _time;
    private readonly InboxSessionService _inbox;

    public ConversationMarkerSessionService(IConversationSocketClient socket, ChannelRoomStore channelRooms, TimeProvider time, InboxSessionService inbox)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(channelRooms);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(inbox);
        _socket = socket;
        _channelRooms = channelRooms;
        _time = time;
        _inbox = inbox;
    }

    /// <summary>Applies the full marker state of a pushed event to the known room.</summary>
    public void OnPush(ConversationMarkerSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _ = this.ApplyPushAsync(s);
    }

    /// <summary>Applies a pushed marker state and raises the room change; awaitable form of <see cref="OnPush"/>.</summary>
    internal async Task ApplyPushAsync(ConversationMarkerSnapshot s)
    {
        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset? until = MuteTimestampCodec.FromWireUnixMs(s.MutedUntilUnixMs);
        await this.ApplyAsync(
            s.ConversationId,
            r => r with
            {
                IsPinned = s.Pinned,
                MutedUntilUtc = until,
                IsMuted = until is { } end && end > now,
                IsMarkedUnread = s.ManualUnread,
            },
            CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Sends the pin call and then the mute call, each only when it changes the stored state; stops at the first refusal.</summary>
    public async Task<OpStatus> ApplyPreferenceAsync(Guid roomId, bool isPinned, long mutedUntilUnixMs, CancellationToken ct)
    {
        if (!_channelRooms.TryGet(roomId, out ConversationRoomItem? room) && !_inbox.TryGetListed(roomId, out room))
        {
            return OpStatus.NotFound;
        }

        DateTimeOffset now = _time.GetUtcNow();
        bool pinChanged = isPinned != room.IsPinned;
        bool muteChanged = mutedUntilUnixMs != RoomMuteState.ToWireUnixMs(room, now);

        if (pinChanged)
        {
            OpStatus pin = await SocketCallGuard.RefusableAsync(() => _socket.SetConversationMarkerAsync(roomId, ConversationMarkerKind.Pin, isPinned, 0, ct), static refused => refused).ConfigureAwait(false);
            if (pin != OpStatus.Ok)
            {
                return pin;
            }

            await this.ApplyAsync(roomId, r => r with { IsPinned = isPinned }, ct).ConfigureAwait(false);
        }

        if (muteChanged)
        {
            bool enabled = mutedUntilUnixMs != 0;
            long until = enabled ? mutedUntilUnixMs : 0;
            OpStatus mute = await _socket.SetConversationMarkerAsync(roomId, ConversationMarkerKind.Mute, enabled, until, ct).ConfigureAwait(false);
            if (mute != OpStatus.Ok)
            {
                return mute;
            }

            DateTimeOffset? mutedUntil = MuteTimestampCodec.FromWireUnixMs(until);
            await this.ApplyAsync(
                roomId,
                r => r with { MutedUntilUtc = mutedUntil, IsMuted = mutedUntil is { } end && end > now },
                ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <summary>Sets or clears the shared manual-unread marker; the stored room changes only when the server accepts.</summary>
    public async Task<OpStatus> SetManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct)
    {
        OpStatus status = await SocketCallGuard.RefusableAsync(() => _socket.SetConversationMarkerAsync(roomId, ConversationMarkerKind.ManualUnread, unread, 0, ct), static refused => refused).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.ApplyAsync(roomId, r => r with { IsMarkedUnread = unread }, ct).ConfigureAwait(false);
        }

        return status;
    }

    private async Task ApplyAsync(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> update, CancellationToken ct)
    {
        // A row only the filtered inbox holds changes there, and nothing of it is stored.
        bool held = _channelRooms.TryGet(roomId, out _);
        _inbox.Change(roomId, update, announce: !held);
        if (!held)
        {
            return;
        }

        await _channelRooms.UpdateAsync(roomId, update, ct).ConfigureAwait(false);
        if (_channelRooms.TryGet(roomId, out ConversationRoomItem? room))
        {
            _channelRooms.RaiseRoomChanged(room);
        }
    }
}

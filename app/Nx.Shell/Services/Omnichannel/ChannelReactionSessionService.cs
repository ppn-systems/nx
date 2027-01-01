// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Sends an agent's channel reaction and keeps the agents' and the customer's chips of the cached message in step.</summary>
internal sealed class ChannelReactionSessionService
{
    private readonly IChannelMessageSocketClient _socket;
    private readonly ChannelRoomStore _rooms;
    private readonly ILocalWorkspaceStore _store;
    private readonly int _messageWindow;

    public ChannelReactionSessionService(IChannelMessageSocketClient socket, ChannelRoomStore rooms, ILocalWorkspaceStore store, int messageWindow)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(store);
        _socket = socket;
        _rooms = rooms;
        _store = store;
        _messageWindow = messageWindow;
    }

    /// <summary>Picks <paramref name="emoji"/> as the agents' reaction; internal rooms are not found and nothing is sent.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct)
    {
        if (!_rooms.TryGet(roomId, out ConversationRoomItem? room))
        {
            return (OpStatus.NotFound, []);
        }

        IReadOnlyList<ChatMessageItem> cached = await _store.LoadMessagesAsync(roomId, _messageWindow, ct).ConfigureAwait(false);
        ChatMessageItem? message = null;
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].MessageId == messageId)
            {
                message = cached[i];
                break;
            }
        }

        if (message is null)
        {
            return (OpStatus.NotFound, []);
        }

        IReadOnlyList<ReactionSummaryItem> current = message.Reactions;
        ReactionPalette? palette = ChannelPresentationTable.For(room.ExternalChannel).Reactions;
        if (palette is null
            || room.IsExternalSendUnavailable
            || !GroupConversationPolicy.AllowsReaction(room)
            || !palette.TryFromEmoji(emoji, out Reaction reaction)
            || message.IsRecalled
            || message.IsInternalNote
            || message.DeliveryState != MessageDeliveryState.Sent)
        {
            return (OpStatus.Invalid, current);
        }

        foreach (ReactionSummaryItem item in current)
        {
            if (item.ReactedByMe && string.Equals(item.Emoji, emoji, StringComparison.Ordinal))
            {
                return (OpStatus.Ok, current);
            }
        }

        OpStatus status = await SocketCallGuard.RefusableAsync(() => _socket.ReactMessageAsync(roomId, messageId, reaction, ct), static refused => refused).ConfigureAwait(false);
        if (status == OpStatus.Unavailable)
        {
            // The server refused because the account cannot send; remember it so the picker shows the same state.
            await _rooms.UpdateAsync(roomId, r => r with { IsExternalSendUnavailable = true }, ct).ConfigureAwait(false);
            if (_rooms.TryGet(roomId, out ConversationRoomItem? unavailableRoom))
            {
                _rooms.RaiseRoomChanged(unavailableRoom);
            }

            return (status, current);
        }

        if (status != OpStatus.Ok)
        {
            return (status, current);
        }

        List<ReactionSummaryItem> updated = [];
        foreach (ReactionSummaryItem item in current)
        {
            if (!item.ReactedByMe)
            {
                updated.Add(item);
            }
        }

        updated.Add(new ReactionSummaryItem(emoji, 1, true));
        try
        {
            await _store.UpsertMessagesAsync(roomId, [new StoredMessage(message with { Reactions = updated }, message.ChangeSeq)], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; a failed write never fails the reaction.
        }

        return (OpStatus.Ok, updated);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;

namespace Nx.Shell.Services.Timeline;

/// <summary>Routes a reaction pick to the omnichannel (Zalo) path for external rooms and to the internal-chat path otherwise.</summary>
internal sealed class ReactionSessionService : IReactionWorkspaceSession
{
    private readonly ChannelReactionSessionService _channel;
    private readonly ChatReactionSessionService _chat;
    private readonly ChannelRoomStore _rooms;

    public ReactionSessionService(ChannelReactionSessionService channel, ChatReactionSessionService chat, ChannelRoomStore rooms)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(rooms);
        _channel = channel;
        _chat = chat;
        _rooms = rooms;
    }

    /// <summary>Picks <paramref name="emoji"/> on a message of <paramref name="roomId"/>.</summary>
    public Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default)
        => _rooms.TryGet(roomId, out _)
            ? _channel.ToggleAsync(roomId, messageId, emoji, ct)
            : _chat.ToggleAsync(roomId, messageId, emoji, ct);
}

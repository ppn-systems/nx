// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Common;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<OpStatus> SetReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(emoji);
        return this.SendMutationAsync<SetReaction>(packet => PopulateSetReaction(packet, roomId, messageId, emoji), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> RemoveReactionAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => this.SendMutationAsync<RemoveReaction>(packet => PopulateRemoveReaction(packet, roomId, messageId), ct);

    internal static void PopulateSetReaction(SetReaction packet, Guid roomId, Guid messageId, string emoji)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
        packet.Emoji = emoji;
    }

    internal static void PopulateRemoveReaction(RemoveReaction packet, Guid roomId, Guid messageId)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
    }
}

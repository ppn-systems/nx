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
    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return this.SendMutationAsync<EditMessage>(packet => PopulateEditMessage(packet, roomId, messageId, body), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => this.SendMutationAsync<RecallMessage>(packet => PopulateRecallMessage(packet, roomId, messageId), ct);

    internal static void PopulateEditMessage(EditMessage packet, Guid roomId, Guid messageId, string body)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
        packet.Body = body;
    }

    internal static void PopulateRecallMessage(RecallMessage packet, Guid roomId, Guid messageId)
    {
        packet.RoomId = roomId;
        packet.MessageId = messageId;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Shell.Services.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services.Composer;

/// <summary>Builds the base row of a message this member just sent; the caller adds what its kind of send has.</summary>
internal static class SentMessageFactory
{
    /// <summary>
    /// The row under the server's <paramref name="messageId"/>, or under <paramref name="clientMessageId"/> while there is
    /// none. A customer conversation (<paramref name="isChannel"/>) gives the agents no colour of their own.
    /// </summary>
    public static ChatMessageItem Create(
        IWorkspaceSessionState state,
        TimeProvider time,
        bool isChannel,
        Guid roomId,
        Guid clientMessageId,
        string body,
        bool ok,
        Guid messageId,
        long seq,
        long createdAtUnixMs)
        => new()
        {
            MessageId = messageId == Guid.Empty ? clientMessageId : messageId,
            RoomId = roomId,
            RoomSeq = seq,
            ClientMessageId = clientMessageId,
            SenderId = state.Account.MemberId,
            SenderName = state.Account.DisplayName,
            SenderColorIndex = isChannel ? 0 : AvatarPalette.FromId(state.Account.MemberId),
            IsMine = true,
            Body = body,
            DeliveryState = ok ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = createdAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(createdAtUnixMs) : time.GetUtcNow(),
        };
}

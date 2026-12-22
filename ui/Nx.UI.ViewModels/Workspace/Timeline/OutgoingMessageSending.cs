// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Sending an <see cref="OutgoingMessage"/>.</summary>
internal static class OutgoingMessageSending
{
    /// <summary>
    /// Sends the message and never throws. A send that ends without an answer (the client's own time limit, a lost
    /// connection) gives a row in <see cref="MessageDeliveryState.NotConfirmed"/>: the server may have stored it.
    /// </summary>
    public static async Task<ChatMessageItem> SendAsync(this OutgoingMessage message, IWorkspaceSession session, TimeProvider time, CancellationToken ct = default)
    {
        try
        {
            ChatMessageItem sent = await CallAsync(message, session, ct).ConfigureAwait(true);
            return sent.Attachment is null && message.Preview is not null ? sent with { Attachment = message.Preview } : sent;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return message.Unsent(session, time, MessageDeliveryState.NotConfirmed);
        }
    }

    /// <summary>The row of this message while the server has not answered for it.</summary>
    public static ChatMessageItem Unsent(this OutgoingMessage message, IWorkspaceSession session, TimeProvider time, MessageDeliveryState state)
        => new()
        {
            MessageId = message.ClientMessageId,
            ClientMessageId = message.ClientMessageId,
            RoomId = message.RoomId,
            RoomSeq = 0,
            SenderId = session.Account.MemberId,
            SenderName = session.Account.DisplayName,
            IsMine = true,
            IsInternalNote = message.IsInternalNote,
            Body = message.Body.Length > 0 ? message.Body : message.File?.FileName ?? message.Forwarded?.FileName ?? string.Empty,
            QuoteReply = message.Quote,
            Attachment = message.Preview ?? message.Forwarded,
            MentionedMemberIds = message.MentionIds,
            MentionAll = message.MentionAll,
            DeliveryState = state,
            CreatedAtUtc = time.GetUtcNow(),
        };

    private static Task<ChatMessageItem> CallAsync(OutgoingMessage message, IWorkspaceSession session, CancellationToken ct)
    {
        if (message.Forwarded is not null)
        {
            return session.ForwardAttachmentMessageAsync(message.RoomId, message.ClientMessageId, message.Forwarded, message.Body, ct);
        }

        return message.File is not null
            ? session.SendAttachmentMessageAsync(message.RoomId, message.ClientMessageId, message.File, message.Body, message.Quote, ct)
            : session.SendMessageAsync(message.RoomId, message.ClientMessageId, message.Body, message.Quote, message.IsInternalNote, message.MentionIds, message.MentionAll, message.ChannelMentions, ct);
    }
}

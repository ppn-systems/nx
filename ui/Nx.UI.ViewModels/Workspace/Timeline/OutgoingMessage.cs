// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Everything needed to send one message, and to send it again under the same client message id, which the server
/// stores only once.
/// </summary>
internal sealed record OutgoingMessage(Guid RoomId, Guid ClientMessageId, string Body)
{
    public QuoteReplyPreview? Quote { get; init; }

    public bool IsInternalNote { get; init; }

    public IReadOnlyList<Guid> MentionIds { get; init; } = [];

    public bool MentionAll { get; init; }

    public IReadOnlyList<ChannelMentionWire> ChannelMentions { get; init; } = [];

    /// <summary>A picked file to upload with the message.</summary>
    public PickedMediaFile? File { get; init; }

    /// <summary>What the row shows for the attachment.</summary>
    public ChatAttachmentPreview? Preview { get; init; }

    /// <summary>The attachment of another message that is forwarded with this one.</summary>
    public ChatAttachmentPreview? Forwarded { get; init; }

    /// <summary>
    /// Sends the message and never throws. A send that ends without an answer (the client's own time limit, a lost
    /// connection) gives a row in <see cref="MessageDeliveryState.NotConfirmed"/>: the server may have stored it.
    /// </summary>
    public async Task<ChatMessageItem> SendAsync(IWorkspaceSession session, TimeProvider time, CancellationToken ct = default)
    {
        try
        {
            ChatMessageItem sent = await this.CallAsync(session, ct).ConfigureAwait(true);
            return sent.Attachment is null && this.Preview is not null ? sent with { Attachment = this.Preview } : sent;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return this.Unsent(session, time, MessageDeliveryState.NotConfirmed);
        }
    }

    /// <summary>The row of this message while the server has not answered for it.</summary>
    public ChatMessageItem Unsent(IWorkspaceSession session, TimeProvider time, MessageDeliveryState state)
        => new()
        {
            MessageId = this.ClientMessageId,
            ClientMessageId = this.ClientMessageId,
            RoomId = this.RoomId,
            RoomSeq = 0,
            SenderId = session.Account.MemberId,
            SenderName = session.Account.DisplayName,
            IsMine = true,
            IsInternalNote = this.IsInternalNote,
            Body = this.Body.Length > 0 ? this.Body : this.File?.FileName ?? this.Forwarded?.FileName ?? string.Empty,
            QuoteReply = this.Quote,
            Attachment = this.Preview ?? this.Forwarded,
            MentionedMemberIds = this.MentionIds,
            MentionAll = this.MentionAll,
            DeliveryState = state,
            CreatedAtUtc = time.GetUtcNow(),
        };

    private Task<ChatMessageItem> CallAsync(IWorkspaceSession session, CancellationToken ct)
    {
        if (this.Forwarded is not null)
        {
            return session.ForwardAttachmentMessageAsync(this.RoomId, this.ClientMessageId, this.Forwarded, this.Body, ct);
        }

        return this.File is not null
            ? session.SendAttachmentMessageAsync(this.RoomId, this.ClientMessageId, this.File, this.Body, this.Quote, ct)
            : session.SendMessageAsync(this.RoomId, this.ClientMessageId, this.Body, this.Quote, this.IsInternalNote, this.MentionIds, this.MentionAll, this.ChannelMentions, ct);
    }
}

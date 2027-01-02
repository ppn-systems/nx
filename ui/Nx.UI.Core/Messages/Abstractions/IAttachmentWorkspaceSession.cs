// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Messages.Abstractions;

/// <summary>
/// Segregated workspace session port for messages that carry a file: sending, sending again and forwarding.
/// </summary>
public interface IAttachmentWorkspaceSession
{
    /// <summary>
    /// Sends an attachment again under the client message id it already has. Nothing is refused on the device: the
    /// server may hold the message and answers a stored send as stored.
    /// </summary>
    Task<ChatMessageItem> RepeatAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default);

    /// <summary>Uploads an image or file attachment to S3-compatible storage and sends a message referencing it.</summary>
    Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default);

    /// <summary>
    /// Forwards an already stored attachment into <paramref name="roomId"/> without uploading: the server clones the stored object into
    /// the destination room and the clone id equals <paramref name="clientMessageId"/>.
    /// </summary>
    Task<ChatMessageItem> ForwardAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct = default);
}

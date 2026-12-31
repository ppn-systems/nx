// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Abstractions.Persistence.Omnichannel.Messaging;

/// <summary>
/// Persistence port for appending agent-authored outbound messages and internal notes.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IOutboundMessageStore
{
    /// <summary>
    /// Appends an agent-authored outbound message and its delivery job; returns <see langword="null"/> when the conversation does not exist.
    /// When <paramref name="splitCaption"/> is <see langword="true"/> and the message has both a body and an attachment, two jobs are created,
    /// <see cref="OutboundPart.Attachment"/> then <see cref="OutboundPart.Text"/>, in the same transaction as the message.
    /// When the file of <paramref name="attachment"/> was deleted or queued for deletion, nothing is stored and the result has
    /// <see cref="AppendOutboundResult.AttachmentUnavailable"/> set, unless this send is stored already.
    /// </summary>
    Task<AppendOutboundResult?> AppendOutboundMessageAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        ChannelAttachment? attachment,
        Guid? quotedMessageId,
        bool splitCaption,
        IReadOnlyList<ChannelMention> mentions,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the message of the conversation already stored under <paramref name="clientMessageId"/>, as a repeat of its append would
    /// answer (<c>Created</c> is <see langword="false"/>, without a job id); <see langword="null"/> when there is none.
    /// </summary>
    Task<AppendOutboundResult?> FindByClientMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        CancellationToken ct = default);

    /// <summary>Appends an internal note (never creates an outbound job); returns <see langword="null"/> when the conversation does not exist.</summary>
    Task<AppendOutboundResult?> AppendInternalNoteAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        CancellationToken ct = default);
}

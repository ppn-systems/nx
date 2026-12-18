// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for appending agent-authored outbound messages and internal notes.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IOutboundMessageStore
{
    /// <summary>Appends an agent-authored outbound message and its delivery job; returns <see langword="null"/> when the conversation does not exist.</summary>
    Task<AppendOutboundResult?> AppendOutboundMessageAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        ChannelAttachment? attachment,
        Guid? quotedMessageId = null,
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

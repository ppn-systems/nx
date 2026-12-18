// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for reading omnichannel messages.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IMessageStore
{
    /// <summary>Gets one message by id, or <see langword="null"/>.</summary>
    Task<ChannelMessageRecord?> GetMessageAsync(OrganizationId organizationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Lists messages with <c>seq &gt; afterSeq</c> in ascending order.</summary>
    Task<IReadOnlyList<ChannelMessageRecord>> GetConversationMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Gets one message by conversation sequence, or <see langword="null"/>.</summary>
    Task<ChannelMessageRecord?> GetMessageBySeqAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        CancellationToken ct = default);

    /// <summary>Gets the provider id of the latest inbound message with <c>afterSeq &lt; seq &lt;= upToSeq</c>, or <see langword="null"/>.</summary>
    Task<string?> GetLatestInboundProviderMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        long upToSeq,
        CancellationToken ct = default);
}

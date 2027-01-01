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
/// Persistence port for reading omnichannel messages.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IChannelMessageStore
{
    /// <summary>Gets one message by id, or <see langword="null"/>.</summary>
    Task<ChannelMessageRecord?> GetMessageAsync(OrganizationId organizationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Lists messages that are new or changed after a change cursor (<c>mod_seq &gt; afterModSeq</c>), in cursor order.</summary>
    Task<IReadOnlyList<ChannelMessageRecord>> GetChangedMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterModSeq,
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

    /// <summary>
    /// Lists up to <paramref name="limit"/> messages with <c>seq &lt; beforeSeq</c>: the newest of the older rows (the page adjacent to
    /// <paramref name="beforeSeq"/>), returned in ascending <c>seq</c> order by the store.
    /// </summary>
    Task<IReadOnlyList<ChannelMessageRecord>> GetOlderMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long beforeSeq,
        int limit,
        CancellationToken ct);

    /// <summary>Gets the lowest-<c>seq</c> stored row that has a provider message id (never an internal note), or <see langword="null"/>.</summary>
    Task<ProviderMessageAnchor?> GetOldestProviderMessageAnchorAsync(
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct);
}

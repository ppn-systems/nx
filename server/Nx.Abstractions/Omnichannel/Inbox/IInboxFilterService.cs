// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Abstractions.Omnichannel.Inbox;

/// <summary>A request for a page of the filtered inbox, as it came over the wire.</summary>
public sealed record InboxListRequest(
    bool NotAnswered,
    bool Unread,
    InboxPhoneFilter Phone,
    Guid AssigneeMemberId,
    bool Unassigned,
    IReadOnlyList<Guid> TagIds,
    IReadOnlyList<Guid> ChannelAccountIds,
    long LastMessageFromUnixMs,
    long LastMessageToUnixMs,
    Guid StageId,
    Guid AfterConversationId,
    long AfterPosition,
    int Limit);

/// <summary>Outcome of a filtered inbox page.</summary>
public readonly record struct InboxListResult(OpStatus Status, IReadOnlyList<ConversationSummary> Conversations, Guid NextConversationId, long NextPosition);

/// <summary>Outcome of the inbox counts.</summary>
public readonly record struct InboxCountsResult(OpStatus Status, InboxCounts? Counts);

/// <summary>The filtered inbox. Both reads need the conversation read permission and keep to what the caller may see.</summary>
public interface IInboxFilterService
{
    /// <summary>Reads one page.</summary>
    Task<InboxListResult> ListAsync(RequestContext context, InboxListRequest request, CancellationToken ct = default);

    /// <summary>Counts not answered, unread and unassigned conversations of the given accounts (empty = all).</summary>
    Task<InboxCountsResult> CountAsync(RequestContext context, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default);
}

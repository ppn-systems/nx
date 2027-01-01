// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>The filters of the inbox; every one set must hold.</summary>
public sealed record InboxListQuery
{
    /// <summary>Gets a value indicating whether only customers who wait for a reply are wanted, the longest waiting first.</summary>
    public bool NotAnswered { get; init; }

    /// <summary>Gets a value indicating whether only unread conversations are wanted.</summary>
    public bool Unread { get; init; }

    /// <summary>Gets whether the contact must have a phone number; either choice returns no group.</summary>
    public InboxPhoneFilter Phone { get; init; }

    /// <summary>Gets the member the conversation must be assigned to; empty = any.</summary>
    public Guid AssigneeMemberId { get; init; }

    /// <summary>Gets a value indicating whether only conversations assigned to nobody are wanted.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Gets the tags of which the conversation must have one; at most 10.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the channel accounts to read; at most 20, empty = all.</summary>
    public IReadOnlyList<Guid> ChannelAccountIds { get; init; } = [];

    /// <summary>Gets the earliest instant of the last message; 0 = no bound.</summary>
    public long LastMessageFromUnixMs { get; init; }

    /// <summary>Gets the instant the last message must be before; 0 = no bound.</summary>
    public long LastMessageToUnixMs { get; init; }

    /// <summary>Gets the step the open deal must stand on; empty = any.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets the most rows a page; 0 = the most the server gives.</summary>
    public int Limit { get; init; }
}

/// <summary>Where a page ended, to ask for the next one with the same filters.</summary>
/// <param name="ConversationId">Conversation the next page starts after.</param>
/// <param name="Position">An opaque value of the server's order.</param>
public sealed record InboxPageKey(Guid ConversationId, long Position);

/// <summary>Client outcome of <c>ListInboxConversations</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Conversations">The page, in order.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
public sealed record InboxListOutcome(OpStatus Status, IReadOnlyList<ConversationSnapshot> Conversations, InboxPageKey? Next)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>GetInboxCounts</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="NotAnswered">Customers who wait for a reply.</param>
/// <param name="Unread">Unread conversations.</param>
/// <param name="Unassigned">Conversations assigned to nobody.</param>
public sealed record InboxCountsOutcome(OpStatus Status, int NotAnswered, int Unread, int Unassigned)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

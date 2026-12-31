// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel.Inbox;

/// <summary>The filters of one read of the inbox; every one set must hold.</summary>
public sealed record InboxFilter
{
    /// <summary>Gets a value indicating whether only single customers who wait for a reply are wanted.</summary>
    public bool NotAnswered { get; init; }

    /// <summary>Gets a value indicating whether only conversations unread for the member are wanted.</summary>
    public bool Unread { get; init; }

    /// <summary>Gets whether the contact must have a phone number, in a direct conversation; <see langword="null"/> = not asked.</summary>
    public bool? HasPhone { get; init; }

    /// <summary>Gets the member the conversation must be assigned to; <see langword="null"/> = any.</summary>
    public Guid? AssigneeMemberId { get; init; }

    /// <summary>Gets a value indicating whether only conversations assigned to nobody are wanted.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Gets the tags of which the conversation must have one; empty = any.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the channel accounts the conversation must belong to one of; empty = any.</summary>
    public IReadOnlyList<Guid> ChannelAccountIds { get; init; } = [];

    /// <summary>Gets the earliest instant of the last message.</summary>
    public DateTimeOffset? LastMessageFrom { get; init; }

    /// <summary>Gets the instant the last message must be before.</summary>
    public DateTimeOffset? LastMessageTo { get; init; }

    /// <summary>Gets the step the contact's open deal must stand on; <see langword="null"/> = any.</summary>
    public Guid? StageId { get; init; }
}

/// <summary>The last row of a page: its order time and id.</summary>
/// <param name="At">Waiting time or last message time; <see langword="null"/> for a conversation without a message.</param>
/// <param name="ConversationId">Its id.</param>
public sealed record InboxCursor(DateTimeOffset? At, Guid ConversationId);

/// <summary>One page of the filtered inbox.</summary>
/// <param name="Conversations">The rows, in order.</param>
/// <param name="Next">What the next page starts after; <see langword="null"/> at the end.</param>
public sealed record InboxPage(IReadOnlyList<ConversationSummary> Conversations, InboxCursor? Next);

/// <summary>The counts of the filter bar.</summary>
/// <param name="NotAnswered">Single customers who wait for a reply.</param>
/// <param name="Unread">Conversations unread for the member.</param>
/// <param name="Unassigned">Conversations assigned to nobody.</param>
public sealed record InboxCounts(int NotAnswered, int Unread, int Unassigned);

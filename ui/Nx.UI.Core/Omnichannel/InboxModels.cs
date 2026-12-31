// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Omnichannel;

/// <summary>What the inbox asks the server for; every filter set must hold.</summary>
public sealed record InboxFilter
{
    /// <summary>Gets a value indicating whether only customers who wait for a reply are wanted.</summary>
    public bool NotAnswered { get; init; }

    /// <summary>Gets a value indicating whether only unread conversations are wanted.</summary>
    public bool Unread { get; init; }

    /// <summary>Gets whether the contact must have a phone number.</summary>
    public InboxPhoneFilter Phone { get; init; }

    /// <summary>Gets the member the conversation must be assigned to; empty = any.</summary>
    public Guid AssigneeMemberId { get; init; }

    /// <summary>Gets a value indicating whether only conversations assigned to nobody are wanted.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Gets the tags of which the conversation must have one.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the earliest instant of the last message; 0 = no bound.</summary>
    public long FromUnixMs { get; init; }

    /// <summary>Gets the instant the last message must be before; 0 = no bound.</summary>
    public long ToUnixMs { get; init; }
}

/// <summary>Where a page of the inbox ended.</summary>
/// <param name="ConversationId">Conversation the next page starts after.</param>
/// <param name="Position">An opaque value of the server's order.</param>
public sealed record InboxKey(Guid ConversationId, long Position);

/// <summary>One page of the filtered inbox.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Conversations">The page, in the server's order.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
public sealed record InboxPage(OpStatus Status, IReadOnlyList<ConversationRoomItem> Conversations, InboxKey? Next);

/// <summary>How many conversations of the inbox match the choices that carry a number.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="NotAnswered">Customers who wait for a reply.</param>
/// <param name="Unread">Unread conversations.</param>
/// <param name="Unassigned">Conversations assigned to nobody.</param>
public sealed record InboxTotals(OpStatus Status, int NotAnswered, int Unread, int Unassigned);

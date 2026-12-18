// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.Domain.Omnichannel.Inbox;

/// <summary>Validated filter criteria of an inbox query (the contract's <c>ConversationQueryWire</c> in domain terms).</summary>
public sealed record OmniInboxQuery
{
    /// <summary>Gets the channel accounts to include; empty for all.</summary>
    public IReadOnlyList<Guid> ChannelAccountIds { get; init; } = [];

    /// <summary>Gets the states to include; empty for all.</summary>
    public IReadOnlyList<ConversationState> States { get; init; } = [];

    /// <summary>Gets the assignee criterion.</summary>
    public AssigneeFilter Assignee { get; init; }

    /// <summary>Gets the member for <see cref="AssigneeFilter.Member"/>.</summary>
    public Guid AssigneeMemberId { get; init; }

    /// <summary>Gets the tags to match; empty for no tag filter.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets a value indicating whether every tag must match instead of any.</summary>
    public bool TagMatchAll { get; init; }

    /// <summary>Gets a value indicating whether only conversations unread by the caller are returned.</summary>
    public bool UnreadOnly { get; init; }

    /// <summary>Gets the reply-state criterion.</summary>
    public ReplyFilter Reply { get; init; }

    /// <summary>Gets the phone criterion.</summary>
    public PhoneFilter Phone { get; init; }

    /// <summary>Gets the inclusive lower bound on the latest message time.</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>Gets the inclusive upper bound on the latest message time.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>Gets the free-text search (customer name, phone digits, message text); empty for none. Never logged.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the sort order.</summary>
    public ConversationSort Sort { get; init; } = ConversationSort.LastMessageDesc;
}

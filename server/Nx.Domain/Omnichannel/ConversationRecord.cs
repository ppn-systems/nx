// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel;

/// <summary>Omnichannel conversation: one provider thread of one channel account.</summary>
public sealed record ConversationRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Conversation identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Channel account that owns the thread.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>External contact.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>Provider thread identifier.</summary>
    public required string ProviderThreadId { get; init; }

    /// <summary>Lifecycle state.</summary>
    public required ConversationState State { get; init; }

    /// <summary>Highest message sequence in this conversation.</summary>
    public long LastSeq { get; init; }

    /// <summary>UTC time of the latest message.</summary>
    public DateTimeOffset? LastMessageAt { get; init; }

    /// <summary>UTC time of the latest inbound message.</summary>
    public DateTimeOffset? LastInboundAt { get; init; }

    /// <summary>Assigned member identifiers.</summary>
    public IReadOnlyList<Guid> AssigneeMemberIds { get; init; } = [];

    /// <summary>Gets the UTC time the oldest unanswered inbound message arrived, or <see langword="null"/> when nothing is waiting.</summary>
    public DateTimeOffset? WaitingSince { get; init; }

    /// <summary>Gets the agents previously assigned (used to keep a returning customer with the same agent).</summary>
    public IReadOnlyList<Guid> PreviousAssigneeMemberIds { get; init; } = [];

    /// <summary>Gets the number of extra agents added by escalation.</summary>
    public int EscalationCount { get; init; }

    /// <summary>Gets whether the conversation is a direct thread or a group.</summary>
    public ChannelConversationKind Kind { get; init; }

    /// <summary>Gets the group member count; <c>0</c> when unknown or not a group.</summary>
    public int GroupMemberCount { get; init; }

    /// <summary>Gets the highest change cursor among the conversation's messages; <c>0</c> when it has none.</summary>
    public long LastModSeq { get; init; }

    /// <summary>UTC creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC last update time.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.Domain.Omnichannel.FollowUps;

/// <summary>A stored follow-up.</summary>
public sealed record FollowUpRecord
{
    /// <summary>Gets the follow-up id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the contact it belongs to.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>Gets the conversation it was made in; empty for a customer without one.</summary>
    public required Guid ConversationId { get; init; }

    /// <summary>Gets what the agent means to do.</summary>
    public required FollowUpKind Kind { get; init; }

    /// <summary>Gets the agent's note; empty when there is none.</summary>
    public string Note { get; init; } = string.Empty;

    /// <summary>Gets the due time.</summary>
    public required DateTimeOffset DueAt { get; init; }

    /// <summary>Gets the member it is for.</summary>
    public required Guid MemberId { get; init; }

    /// <summary>Gets the member who made it.</summary>
    public required Guid CreatedByMemberId { get; init; }

    /// <summary>Gets when it was made.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets the version a finish or a cancel is based on.</summary>
    public required int Version { get; init; }

    /// <summary>Gets when it was finished; <see langword="null"/> when open.</summary>
    public DateTimeOffset? DoneAt { get; init; }

    /// <summary>Gets who finished it; <see langword="null"/> when open.</summary>
    public Guid? DoneByMemberId { get; init; }
}

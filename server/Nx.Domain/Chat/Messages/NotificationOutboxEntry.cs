// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Privacy-preserving push notification outbox entry containing only identifiers and trigger reason (never message text).
/// </summary>
public sealed record NotificationOutboxEntry
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Unique outbox entry identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Recipient member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Room identifier; empty when the entry is not about a room.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Customer conversation identifier; empty when the entry is not about one.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>The customer, for an entry about one who has no conversation; empty otherwise.</summary>
    public Guid ContactId { get; init; }

    /// <summary>Committed room sequence that triggered the notification.</summary>
    public long RoomSeq { get; init; }

    /// <summary>Coarse notification reason.</summary>
    public NotificationReason Reason { get; init; }

    /// <summary>Delivery attempt count.</summary>
    public short Attempts { get; init; }
}

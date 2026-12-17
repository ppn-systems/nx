// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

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

    /// <summary>Room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Committed room sequence that triggered the notification.</summary>
    public long RoomSeq { get; init; }

    /// <summary>Coarse notification reason.</summary>
    public NotificationReason Reason { get; init; }

    /// <summary>Delivery attempt count.</summary>
    public short Attempts { get; init; }

    /// <summary>UTC due timestamp.</summary>
    public DateTimeOffset DueAt { get; init; }
}

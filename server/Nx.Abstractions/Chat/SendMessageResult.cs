// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Durable acknowledgement outcome of <see cref="IRoomMessagingService.SendMessageAsync"/>.
/// </summary>
public sealed record SendMessageResult
{
    /// <summary>Operation status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Target room identifier.</summary>
    public RoomId RoomId { get; init; }

    /// <summary>Echoed client idempotency key.</summary>
    public Guid ClientMessageId { get; init; }

    /// <summary>Durable server-assigned message identifier.</summary>
    public MessageId MessageId { get; init; }

    /// <summary>Durable gapless per-room sequence.</summary>
    public long RoomSeq { get; init; }

    /// <summary>Server UTC commit timestamp.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The committed message, on success.</summary>
    public MessageRecord? Message { get; init; }
}

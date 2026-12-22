// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Push;

/// <summary>
/// The result of dispatching one claimed <c>notification_outbox</c> row. Carries only ids, a state, a short machine code
/// and a due time; never message text or device tokens.
/// </summary>
public sealed record PushJobOutcome
{
    /// <summary>Gets the outbox row the outcome belongs to.</summary>
    public required Guid OutboxId { get; init; }

    /// <summary>Gets the new state; only <see cref="PushDeliveryState.Sent"/>, <see cref="PushDeliveryState.Pending"/> (retry), <see cref="PushDeliveryState.Failed"/> and <see cref="PushDeliveryState.NoDevice"/> are valid.</summary>
    public required PushDeliveryState State { get; init; }

    /// <summary>Gets the short machine failure code; empty for <see cref="PushDeliveryState.Sent"/>.</summary>
    public required string FailureCode { get; init; }

    /// <summary>Gets the next due time; required when <see cref="State"/> is <see cref="PushDeliveryState.Pending"/>.</summary>
    public DateTimeOffset? DueAt { get; init; }

    /// <summary>Gets the ids of devices whose provider token was reported dead during this dispatch.</summary>
    public IReadOnlyList<Guid> InvalidatedDeviceIds { get; init; } = [];
}

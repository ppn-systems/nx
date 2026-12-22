// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Push;

/// <summary>Delivery state of a <c>notification_outbox</c> row.</summary>
public enum PushDeliveryState : short
{
    /// <summary>Waiting to be claimed.</summary>
    Pending = 1,

    /// <summary>Claimed by a push worker.</summary>
    Sending = 2,

    /// <summary>At least one device accepted the notification.</summary>
    Sent = 3,

    /// <summary>Permanently failed after the retry budget.</summary>
    Failed = 4,

    /// <summary>No deliverable device exists for the recipient.</summary>
    NoDevice = 5,
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// Outbound delivery state of an omnichannel message.
/// </summary>
public enum DeliveryState : byte
{
    /// <summary>Not applicable (inbound or internal note).</summary>
    None = 0,

    /// <summary>Queued for delivery.</summary>
    Pending = 1,

    /// <summary>Delivered to the provider.</summary>
    Sent = 2,

    /// <summary>Delivery failed.</summary>
    Failed = 3,

    /// <summary>At least one part of the message reached the provider and another part failed permanently.</summary>
    PartiallySent = 4,
}

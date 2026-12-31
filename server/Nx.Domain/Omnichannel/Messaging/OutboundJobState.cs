// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>State of an outbound delivery job.</summary>
public enum OutboundJobState : short
{
    /// <summary>Waiting to be claimed.</summary>
    Pending = 1,

    /// <summary>Claimed by a connector.</summary>
    Sending = 2,

    /// <summary>Delivered to the provider.</summary>
    Sent = 3,

    /// <summary>Failed permanently.</summary>
    Failed = 4,
}

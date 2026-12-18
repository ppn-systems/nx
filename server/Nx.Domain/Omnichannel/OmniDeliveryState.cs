// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Delivery state of an omnichannel message.</summary>
public enum OmniDeliveryState : short
{
    /// <summary>Not applicable (inbound or internal note).</summary>
    None = 0,

    /// <summary>Queued for provider delivery.</summary>
    Pending = 1,

    /// <summary>Delivered to the provider.</summary>
    Sent = 2,

    /// <summary>Delivery failed permanently.</summary>
    Failed = 3,
}

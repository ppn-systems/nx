// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Delivery lifecycle state shown on outgoing message bubbles.
/// </summary>
public enum MessageDeliveryState
{
    /// <summary>Committed by the server (<c>SendMessageReply</c> received).</summary>
    Sent = 1,

    /// <summary>Read by at least one peer/recipient.</summary>
    Seen = 2,

    /// <summary>Non-retryable failure requiring manual retry or delete.</summary>
    Failed = 3,

    /// <summary>Some parts were delivered and a later part failed permanently.</summary>
    PartiallySent = 4,
}

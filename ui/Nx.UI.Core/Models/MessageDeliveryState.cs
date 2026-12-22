// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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

    /// <summary>Sent without an answer: the server may or may not have stored it.</summary>
    NotConfirmed = 5,

    /// <summary>A message held on this device is being sent again.</summary>
    Sending = 6,
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// Direction or nature of an omnichannel message.
/// </summary>
public enum MessageDirection : byte
{
    /// <summary>Received from the customer.</summary>
    Inbound = 1,

    /// <summary>Sent to the customer.</summary>
    Outbound = 2,

    /// <summary>Internal note never delivered to the customer.</summary>
    InternalNote = 3,
}

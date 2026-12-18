// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Direction of an omnichannel message.</summary>
public enum OmniMessageDirection : short
{
    /// <summary>Received from the external contact.</summary>
    Inbound = 1,

    /// <summary>Sent to the external contact.</summary>
    Outbound = 2,

    /// <summary>Internal agent note; never leaves Nx.</summary>
    InternalNote = 3,
}

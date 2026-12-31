// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>What an outbound job asks the connector to do.</summary>
public enum OutboundJobKind : short
{
    /// <summary>Deliver the message (text or image, optionally quoting another message).</summary>
    Send = 1,

    // Value 2 was outbound recall (retired in 202); the numbers are stored, so React keeps 3.
    /// <summary>Apply an agent reaction to a message; the job references the target message.</summary>
    React = 3,
}

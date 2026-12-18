// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>What an outbound job asks the connector to do.</summary>
public enum OutboundJobKind : short
{
    /// <summary>Deliver the message (text or image, optionally quoting another message).</summary>
    Send = 1,

    /// <summary>Recall (undo) a previously delivered message; the job references the target message.</summary>
    Recall = 2,

    /// <summary>Apply an agent reaction to a message; the job references the target message.</summary>
    React = 3,
}

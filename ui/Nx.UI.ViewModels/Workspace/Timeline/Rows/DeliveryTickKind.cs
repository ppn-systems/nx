// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>Vector delivery tick shown next to an outgoing message.</summary>
public enum DeliveryTickKind
{
    /// <summary>No tick (incoming messages).</summary>
    None = 0,

    /// <summary>Single check: the message was sent.</summary>
    Sent = 1,

    /// <summary>Double check: the message was seen/delivered.</summary>
    Delivered = 2,

    /// <summary>Alert: sending failed or only partly succeeded.</summary>
    Alert = 3,

    /// <summary>Clock: the server holds the reply and the platform has not taken it yet.</summary>
    Waiting = 4,
}

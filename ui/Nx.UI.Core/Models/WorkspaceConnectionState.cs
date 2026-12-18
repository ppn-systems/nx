// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>Connection state of a signed-in workspace session as the shell needs to show it.</summary>
public enum WorkspaceConnectionState
{
    /// <summary>Authenticated on a live connection.</summary>
    Connected = 0,

    /// <summary>Restoring or re-establishing the connection.</summary>
    Reconnecting = 1,

    /// <summary>The session has ended.</summary>
    SignedOut = 2,
}

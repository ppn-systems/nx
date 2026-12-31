// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Workspace;

/// <summary>Connection state of a signed-in workspace session as the shell needs to show it.</summary>
public enum WorkspaceConnectionState
{
    /// <summary>Authenticated on a live connection.</summary>
    Connected = 0,

    /// <summary>Restoring or re-establishing the connection.</summary>
    Reconnecting = 1,

    /// <summary>The session has ended.</summary>
    SignedOut = 2,

    /// <summary>
    /// The server could not prove its pinned identity, so the app does not connect to it. Offline as
    /// <see cref="Reconnecting"/>; it holds until the server proves the identity again.
    /// </summary>
    ServerKeyChanged = 3,
}

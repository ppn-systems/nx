// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Abstractions;

/// <summary>A session whose connection can be looked at before its own next look. Optional: probed with <c>is</c>.</summary>
public interface IConnectionCheckWorkspaceSession
{
    /// <summary>
    /// Checks the connection, or ends the wait for the next attempt. Returns at once, opens nothing and does nothing for
    /// a session that has ended.
    /// </summary>
    void CheckConnectionNow();

    /// <summary>
    /// Whether a check of a connection that called itself up is not answered yet: it is no proof of the server until it
    /// is.
    /// </summary>
    bool IsConnectionUnproven { get; }
}

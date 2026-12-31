// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Workspace.Abstractions;

/// <summary>A session whose connection can be looked at before its own next look. Optional: probed with <c>is</c>.</summary>
public interface IConnectionCheckWorkspaceSession
{
    /// <summary>
    /// Checks the connection, or ends the wait for the next attempt. Returns at once, opens nothing and does nothing for
    /// a session that has ended.
    /// </summary>
    void CheckConnectionNow();

    /// <summary>
    /// How often the server has shown that it is there; a greater number is a new proof. <see langword="null"/> for a
    /// session that cannot tell.
    /// </summary>
    long? ConnectionProofs { get; }
}

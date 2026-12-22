// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>What the caller may do when recalling a channel message; the server stays authoritative.</summary>
/// <param name="CanHandle">The caller may handle omnichannel conversations (what the recall packet needs).</param>
/// <param name="CanAssign">The caller has the assign permission and may recall another agent's message.</param>
internal readonly record struct RecallAuthority(bool CanHandle, bool CanAssign)
{
    /// <summary>Gets an authority that offers nothing.</summary>
    public static RecallAuthority None => default;
}

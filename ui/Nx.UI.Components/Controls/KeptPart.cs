// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Components.Controls;

/// <summary>
/// A dialog, pane or section that is built when it is first shown and is hidden, not dropped, from then on. Its place in
/// the tree never changes, so what is drawn over what stays as written.
/// </summary>
public sealed class KeptPart : LazyPart
{
    /// <inheritdoc />
    protected override void OnShownChanged()
    {
        if (this.IsShown)
        {
            base.OnShownChanged();
        }
    }
}

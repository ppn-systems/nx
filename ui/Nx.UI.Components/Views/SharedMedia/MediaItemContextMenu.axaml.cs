// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.SharedMedia;

/// <summary>Context menu of one shared-media item, used by the three storage lists.</summary>
public sealed partial class MediaItemContextMenu : ContextMenu
{
    /// <summary>Initializes a new <see cref="MediaItemContextMenu"/>.</summary>
    public MediaItemContextMenu() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ContextMenu);
}

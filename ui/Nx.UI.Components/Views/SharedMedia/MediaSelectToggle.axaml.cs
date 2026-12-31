// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.SharedMedia;

/// <summary>Overlay that selects or deselects one shared-media item while the pane is selecting.</summary>
public sealed partial class MediaSelectToggle : Button
{
    /// <summary>Initializes a new <see cref="MediaSelectToggle"/>.</summary>
    public MediaSelectToggle() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Button);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>Hover actions of one message: quote, forward and the more menu.</summary>
public sealed partial class MessageActionsBar : StackPanel
{
    /// <summary>Initializes a new <see cref="MessageActionsBar"/>.</summary>
    public MessageActionsBar() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(StackPanel);

    /// <summary>Side of the more button the menu opens toward.</summary>
    public PlacementMode MenuPlacement
    {
        get => ((Flyout)MoreButton.Flyout!).Placement;
        set => ((Flyout)MoreButton.Flyout!).Placement = value;
    }
}

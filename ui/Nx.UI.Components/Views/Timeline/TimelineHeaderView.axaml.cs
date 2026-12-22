// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>Header of the open conversation: avatar, title, labels and the room actions.</summary>
public sealed partial class TimelineHeaderView : UserControl
{
    /// <summary>Initializes a new <see cref="TimelineHeaderView"/>.</summary>
    public TimelineHeaderView() => this.InitializeComponent();

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => MobileBackButton.IsVisible = isCompact;
}

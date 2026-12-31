// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>Header of the open conversation: avatar, title, labels and the room actions.</summary>
public sealed partial class TimelineHeaderView : UserControl
{
    /// <summary>Initializes a new <see cref="TimelineHeaderView"/>.</summary>
    public TimelineHeaderView()
    {
        this.InitializeComponent();
        CompactBadgeSlot.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                this.PlaceBadge();
            }
        };
        this.DataContextChanged += (_, _) => this.PlaceBadge();
    }

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => MobileBackButton.IsVisible = isCompact;

    // There is one badge: on a phone it stands beside the name, which is a button and cannot hold another.
    private void PlaceBadge()
    {
        bool isCompact = (this.DataContext as WorkspaceViewModel)?.Navigation.IsCompactLayout ?? false;
        Decorator from = isCompact ? DesktopBadgeSlot : CompactBadgeSlot;
        Decorator to = isCompact ? CompactBadgeSlot : DesktopBadgeSlot;
        if (from.Child is { } badge)
        {
            from.Child = null;
            to.Child = badge;
        }
    }
}

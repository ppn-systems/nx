// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>Hover actions of one message: quote, forward and the more menu.</summary>
public sealed partial class MessageActionsBar : StackPanel
{
    /// <summary>Initializes a new <see cref="MessageActionsBar"/>.</summary>
    public MessageActionsBar()
    {
        this.InitializeComponent();
        MoreButton.Flyout!.Closed += (_, _) => TouchActions.IsVisible = false;
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(StackPanel);

    /// <summary>
    /// Opens the menu at <paramref name="anchor"/> for a finger, with what the hover buttons offer a pointer; false
    /// when the message has no actions.
    /// </summary>
    public bool ShowTouchMenu(Control anchor)
    {
        if (this.DataContext is not MessageEntryViewModel { HasMessageActions: true })
        {
            return false;
        }

        TouchActions.IsVisible = true;
        MoreButton.Flyout!.ShowAt(anchor);
        return true;
    }

    /// <summary>Side of the more button the menu opens toward.</summary>
    public PlacementMode MenuPlacement
    {
        get => ((Flyout)MoreButton.Flyout!).Placement;
        set => ((Flyout)MoreButton.Flyout!).Placement = value;
    }
}

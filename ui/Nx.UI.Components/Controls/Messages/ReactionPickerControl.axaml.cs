// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Nx.UI.Components.Controls.Messages;

/// <summary>
/// Round reaction trigger whose flyout lays the six Zalo reactions out in a single horizontal row.
/// </summary>
public sealed partial class ReactionPickerControl : UserControl
{
    /// <summary>Initializes a new <see cref="ReactionPickerControl"/>.</summary>
    public ReactionPickerControl()
    {
        this.InitializeComponent();
        if (TriggerButton.Flyout is Flyout flyout)
        {
            flyout.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.SlideX | PopupPositionerConstraintAdjustment.FlipY;
            if (flyout.Content is Border { Child: ItemsControl list })
            {
                // A plain Flyout stays open when a child button runs its command; close it once the pick is made.
                list.AddHandler(Button.ClickEvent, (_, _) => Dispatcher.UIThread.Post(flyout.Hide), RoutingStrategies.Bubble, handledEventsToo: true);
            }
        }
    }
}

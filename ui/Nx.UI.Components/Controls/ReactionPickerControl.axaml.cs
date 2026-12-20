// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Round reaction trigger whose flyout lays the six Zalo reactions out in a single horizontal row.
/// </summary>
public sealed partial class ReactionPickerControl : UserControl
{
    /// <summary>Initializes a new <see cref="ReactionPickerControl"/>.</summary>
    public ReactionPickerControl()
    {
        this.InitializeComponent();
        if (this.TriggerButton.Flyout is Flyout flyout)
        {
            flyout.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.SlideX | PopupPositionerConstraintAdjustment.FlipY;
        }
    }
}

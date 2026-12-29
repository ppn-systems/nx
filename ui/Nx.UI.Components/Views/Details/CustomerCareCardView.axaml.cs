// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Details;

/// <summary>The sales care card of the open customer.</summary>
public partial class CustomerCareCardView : UserControl
{
    private const double FlyoutWidth = 300;

    /// <summary>Initializes a new <see cref="CustomerCareCardView"/>.</summary>
    public CustomerCareCardView()
    {
        this.InitializeComponent();
        this.CareTaskPopup.Opened += this.PlaceTaskForm;
        AmountBoxBehavior.Attach(this.CareNeedAmountBox, this.RefuseAmount);
        AmountBoxBehavior.Attach(this.CareWonAmountBox, this.RefuseAmount);
    }

    private void RefuseAmount() => (this.DataContext as WorkspaceViewModel)?.CustomerCare.RefuseAmount();

    // On the phone the form is a sheet at the bottom of the screen; on the desktop it hangs below the task row.
    private void PlaceTaskForm(object? sender, EventArgs e)
    {
        if (this.CareTaskPopup.Child is not CustomerTaskFormView form
            || form.FindControl<Border>("TaskFormRoot") is not { } root
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        bool sheet = this.DataContext is WorkspaceViewModel { Navigation.IsCompactLayout: true };
        root.Width = sheet ? top.ClientSize.Width - (root.Margin.Left + root.Margin.Right) : FlyoutWidth;
        root.MaxHeight = top.ClientSize.Height * 0.85;
        this.CareTaskPopup.PlacementTarget = sheet ? top : this.CareTaskAnchor;
        this.CareTaskPopup.Placement = sheet ? PlacementMode.AnchorAndGravity : PlacementMode.Bottom;
        this.CareTaskPopup.PlacementAnchor = sheet ? PopupAnchor.Bottom : PopupAnchor.None;
        this.CareTaskPopup.PlacementGravity = sheet ? PopupGravity.Top : PopupGravity.None;
    }
}

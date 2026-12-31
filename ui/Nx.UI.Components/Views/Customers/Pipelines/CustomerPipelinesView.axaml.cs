// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>
/// The member's own pipelines and their steps. A line is ordered by dragging its handle, or with its up and down buttons.
/// </summary>
public partial class CustomerPipelinesView : UserControl
{
    private (CustomerPipelineLineViewModel Line, ItemsControl List)? _dragged;

    /// <summary>Creates the view.</summary>
    public CustomerPipelinesView()
    {
        this.InitializeComponent();
        this.AddHandler(PointerPressedEvent, this.OnPressed, RoutingStrategies.Tunnel);
        this.AddHandler(PointerReleasedEvent, this.OnReleased, RoutingStrategies.Tunnel);
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragged = null;
        if (e.Source is Visual source
            && source.GetSelfAndVisualAncestors().OfType<Border>().Any(static b => b.Classes.Contains("handle"))
            && source.GetSelfAndVisualAncestors().OfType<Control>().Select(static c => c.DataContext)
                .OfType<CustomerPipelineLineViewModel>().FirstOrDefault() is { } line
            && source.GetVisualAncestors().OfType<ItemsControl>().FirstOrDefault() is { } list)
        {
            _dragged = (line, list);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragged is not { } dragged)
        {
            return;
        }

        _dragged = null;
        e.Pointer.Capture(null);
        e.Handled = true;

        // Its new place among the active lines: after every other one whose middle is above the pointer.
        int to = Enumerable.Range(0, dragged.List.ItemCount)
            .Select(dragged.List.ContainerFromIndex)
            .Count(c => c is { DataContext: CustomerPipelineLineViewModel { IsActive: true } other } && !ReferenceEquals(other, dragged.Line)
                && e.GetPosition(c).Y > c.Bounds.Height / 2);
        if (this.DataContext is WorkspaceViewModel workspace)
        {
            _ = workspace.Customers.Pipelines.ReorderAsync(dragged.Line, to);
        }
    }
}

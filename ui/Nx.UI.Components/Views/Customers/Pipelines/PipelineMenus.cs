// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>The menus that name pipelines. A name can be long and a phone narrow, so it wraps.</summary>
internal static class PipelineMenus
{
    private const double TextWidth = 220;

    public static TextBlock Text(string name) => new() { Text = name, TextWrapping = TextWrapping.Wrap, MaxWidth = TextWidth };

    /// <summary>Opens a menu under a button; the one before it closes.</summary>
    public static ContextMenu Open(Control anchor, IReadOnlyList<MenuItem> entries, ContextMenu? before)
    {
        before?.Close();
        ContextMenu menu = new() { ItemsSource = entries, Placement = PlacementMode.BottomEdgeAlignedLeft };
        menu.Open(anchor);
        return menu;
    }
}

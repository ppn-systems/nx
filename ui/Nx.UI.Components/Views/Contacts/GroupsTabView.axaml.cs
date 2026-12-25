// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Nx.UI.Components.Views.Contacts;

/// <summary>
/// Joined groups tab of the contacts workspace.
/// </summary>
public sealed partial class GroupsTabView : UserControl
{
    /// <summary>Initializes a new <see cref="GroupsTabView"/>.</summary>
    public GroupsTabView() => this.InitializeComponent();

    // The menu is drawn over everything: it goes, so that the question it asked can be read. Posted, after the command ran.
    private void OnLeaveGroupClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.FindLogicalAncestorOfType<Popup>() is { } menu)
        {
            Dispatcher.UIThread.Post(() => menu.IsOpen = false);
        }
    }
}

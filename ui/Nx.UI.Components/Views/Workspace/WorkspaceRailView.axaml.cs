// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Nx.UI.Components.Views.Workspace;

/// <summary>
/// Desktop navigation rail with the account and settings menus.
/// </summary>
public sealed partial class WorkspaceRailView : UserControl
{
    /// <summary>Initializes a new <see cref="WorkspaceRailView"/>.</summary>
    public WorkspaceRailView() => this.InitializeComponent();

    /// <summary>Closes the account and settings flyouts.</summary>
    public void HideFlyouts()
    {
        AvatarMenuButton.Flyout?.Hide();
        SettingsGearButton.Flyout?.Hide();
    }

    // The question is drawn in the window, under an open flyout.
    private void OnSignOutClick(object? sender, RoutedEventArgs e) => this.HideFlyouts();
}

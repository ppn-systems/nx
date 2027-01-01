// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Interactivity;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;

namespace Nx.UI.Components.Views.Rooms;

/// <summary>
/// Dialog for selecting the disappearing-message timer.
/// </summary>
public sealed partial class RoomDisappearingDialogView : UserControl
{
    /// <summary>Initializes a new <see cref="RoomDisappearingDialogView"/>.</summary>
    public RoomDisappearingDialogView() => this.InitializeComponent();

    private void OnOptionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: DisappearingOptionViewModel option } && this.DataContext is RoomDisappearingViewModel vm)
        {
            vm.SelectCommand.Execute(option.Seconds);
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.Components.Views;

/// <summary>
/// Modal dialog for selecting the disappearing-message timer.
/// </summary>
public sealed partial class RoomDisappearingModalView : UserControl
{
    /// <summary>Initializes a new <see cref="RoomDisappearingModalView"/>.</summary>
    public RoomDisappearingModalView() => this.InitializeComponent();

    private void OnOptionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: DisappearingOptionViewModel option } && this.DataContext is RoomDisappearingViewModel vm)
        {
            vm.SelectCommand.Execute(option.Seconds);
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is RoomDisappearingViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}

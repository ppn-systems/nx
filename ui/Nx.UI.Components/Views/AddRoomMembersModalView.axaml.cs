// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.Components.Views;

/// <summary>
/// Modal dialog for selecting organization colleagues to add to the active group or channel.
/// </summary>
public sealed partial class AddRoomMembersModalView : UserControl
{
    /// <summary>Initializes a new <see cref="AddRoomMembersModalView"/>.</summary>
    public AddRoomMembersModalView() => this.InitializeComponent();

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is AddRoomMembersModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}

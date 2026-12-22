// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace.Omnichannel;

namespace Nx.UI.Components.Views;

/// <summary>
/// Modal dialog that looks up a user by phone, sends a friend request and withdraws requests sent in this session.
/// </summary>
public sealed partial class ChannelFriendRequestModalView : UserControl
{
    /// <summary>Initializes a new <see cref="ChannelFriendRequestModalView"/>.</summary>
    public ChannelFriendRequestModalView() => this.InitializeComponent();

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is ChannelFriendRequestModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}

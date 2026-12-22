// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;

namespace Nx.UI.Components.Views;

/// <summary>
/// Two-pane Zalo-style Contacts workspace view with Friends list,
/// Joined groups, Friend requests, and Group invitations.
/// </summary>
public sealed partial class ContactsView : UserControl
{
    private WorkspaceViewModel? _attachedVm;

    /// <summary>Initializes a new <see cref="ContactsView"/>.</summary>
    public ContactsView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
        FriendsListBox.ContainerPrepared += OnFriendContainerPrepared;
        FriendsListBox.KeyDown += OnFriendsListKeyDown;
    }

    private static void OnFriendContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is ListBoxItem item)
        {
            item.Classes.Set("friend", item.DataContext is FriendContactItemViewModel);
        }
    }

    private static void OnFriendsListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter
            && !e.Handled
            && sender is ListBox { SelectedItem: FriendContactItemViewModel friend })
        {
            friend.OpenChatCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _attachedVm?.Contacts.Friends.ScrollToAlphaGroupRequested -= this.OnScrollToAlphaGroupRequested;

        _attachedVm = this.DataContext as WorkspaceViewModel;
        _attachedVm?.Contacts.Friends.ScrollToAlphaGroupRequested += this.OnScrollToAlphaGroupRequested;
    }

    private void OnScrollToAlphaGroupRequested(ContactAlphaGroupViewModel group)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_attachedVm is null)
            {
                return;
            }

            ObservableRangeList<ContactListRowViewModel> rows = _attachedVm.Contacts.Friends.FriendRows;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] is ContactAlphaHeaderRowViewModel header
                    && string.Equals(header.Letter, group.Letter, StringComparison.Ordinal))
                {
                    FriendsListBox.ScrollIntoView(header);
                    break;
                }
            }
        }, DispatcherPriority.Background);
}

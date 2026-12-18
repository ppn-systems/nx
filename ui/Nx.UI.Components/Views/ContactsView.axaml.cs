// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Avalonia.Controls;
using Avalonia.Threading;
using Nx.UI.ViewModels.Workspace;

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
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _attachedVm?.Contacts.ScrollToAlphaGroupRequested -= this.OnScrollToAlphaGroupRequested;

        _attachedVm = this.DataContext as WorkspaceViewModel;
        _attachedVm?.Contacts.ScrollToAlphaGroupRequested += this.OnScrollToAlphaGroupRequested;
    }

    private void OnScrollToAlphaGroupRequested(ContactAlphaGroupViewModel group)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_attachedVm is null)
            {
                return;
            }

            int index = _attachedVm.Contacts.FriendGroups.IndexOf(group);
            if (index >= 0)
            {
                Control? container = this.FriendsGroupsItemsControl.ContainerFromIndex(index);
                container?.BringIntoView();
            }
        }, DispatcherPriority.Background);
}

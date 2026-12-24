// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Sections;

/// <summary>Which section and screen is shown, and the conversation that moving there opens.</summary>
internal sealed class SectionSwitcher : IDisposable
{
    private readonly IUIDispatcher _dispatcher;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageComposerViewModel _composer;
    private readonly ConversationListViewModel _list;
    private readonly ContactsViewModel _contacts;
    private readonly RoomOpener _opener;
    private bool _disposed;

    public SectionSwitcher(
        IUIDispatcher dispatcher,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        MessageComposerViewModel composer,
        ConversationListViewModel list,
        ContactsViewModel contacts,
        RoomOpener opener)
    {
        _dispatcher = dispatcher;
        _navigation = navigation;
        _room = room;
        _composer = composer;
        _list = list;
        _contacts = contacts;
        _opener = opener;
        _navigation.PropertyChanged += this.OnNavigationChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
    }

    // What the sidebar search can find depends on the section, and more than this class moves between sections.
    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            _list.MessageSearch.SetQuery(_list.SearchQuery);
        }
    }

    /// <summary>Updates compact-layout mode and resets mobile-only overlays when returning to desktop width.</summary>
    public void SetCompactLayout(bool isCompact)
    {
        if (_navigation.IsCompactLayout == isCompact)
        {
            return;
        }

        _navigation.IsCompactLayout = isCompact;
        if (!isCompact)
        {
            _navigation.IsMobileDetailsOpen = false;
            _composer.Panels.CloseAll();
            if (_navigation.ActiveSection == WorkspaceSection.PersonalMe)
            {
                _ = this.SwitchAsync(WorkspaceSection.InternalChat);
            }
        }
    }

    public void OnConversationPicked(Guid roomId)
    {
        if (roomId == _room.ActiveRoomId)
        {
            if (_navigation.IsCompactLayout && !_navigation.IsMobileConversationOpen)
            {
                _navigation.IsMobileDetailsOpen = false;
                _navigation.IsMobileConversationOpen = true;
            }

            return;
        }

        _dispatcher.Post(() =>
        {
            if (!_disposed && roomId != _room.ActiveRoomId)
            {
                _ = this.SelectRoomFromUIAsync(roomId);
            }
        });
    }

    public async Task SwitchAsync(WorkspaceSection section)
    {
        if (_navigation.ActiveSection == section)
        {
            if (_navigation.IsCompactLayout && section is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel)
            {
                this.BackToList();
            }

            return;
        }

        _navigation.IsMobileDetailsOpen = false;
        _composer.Panels.CloseAll();
        _navigation.IsMobileConversationOpen = false;

        _navigation.ActiveSection = section;
        if (section == WorkspaceSection.PersonalMe)
        {
            return;
        }

        _list.ActiveFilter = ConversationFilterKind.All;
        _list.IsStrangersFilterActive = false;
        _list.RebuildFilterTabs();
        _list.RefreshConversationList();

        if (section == WorkspaceSection.Contacts)
        {
            await _contacts.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (_navigation.IsCompactLayout)
        {
            _list.ClearSelection();

            return;
        }

        if (_list.Conversations.Count > 0)
        {
            await _opener.SelectAsync(_list.Conversations[0].RoomId, false, CancellationToken.None).ConfigureAwait(true);
        }
    }

    public void BackToList()
    {
        _navigation.IsMobileDetailsOpen = false;
        _composer.Panels.CloseAll();
        _navigation.IsMobileConversationOpen = false;

        _list.ClearSelection();
    }

    public void ToggleDetails()
    {
        if (_navigation.IsCompactLayout)
        {
            _composer.Panels.CloseAll();
            _room.DetailsDrawer.SubPane = DetailsSubPane.Overview;
            _navigation.IsMobileDetailsOpen = !_navigation.IsMobileDetailsOpen;
            return;
        }

        _navigation.IsDetailsPaneOpen = !_navigation.IsDetailsPaneOpen;
    }

    public async Task OpenStrangersAsync()
    {
        _navigation.ActiveSection = WorkspaceSection.InternalChat;
        _list.ActiveFilter = ConversationFilterKind.All;
        _list.IsStrangersFilterActive = true;
        _list.RebuildFilterTabs();
        _list.RefreshConversationList();

        // A phone shows the list: a chat opens, and is marked read, only when the user picks it.
        if (_navigation.IsCompactLayout)
        {
            this.BackToList();
            return;
        }

        if (_list.Conversations.Count > 0)
        {
            await _opener.SelectAsync(_list.Conversations[0].RoomId, false, CancellationToken.None).ConfigureAwait(true);
        }
    }

    public async Task ClearStrangersAsync()
    {
        if (!_list.IsStrangersFilterActive)
        {
            return;
        }

        _list.IsStrangersFilterActive = false;
        _list.RefreshConversationList();

        if (_navigation.IsCompactLayout)
        {
            this.BackToList();
            return;
        }

        if (_list.Conversations.Count > 0
            && (_room.ActiveRoomId == Guid.Empty || _list.FindConversationItem(_room.ActiveRoomId) is null))
        {
            await _opener.SelectAsync(_list.Conversations[0].RoomId, false, CancellationToken.None).ConfigureAwait(true);
        }
    }

    public Task OpenCustomerChannelAsync(Guid roomId)
    {
        _navigation.IsMobileDetailsOpen = false;
        return this.SelectRoomFromUIAsync(roomId);
    }

    private async Task SelectRoomFromUIAsync(Guid roomId)
    {
        try
        {
            await _opener.SelectAsync(roomId, false, CancellationToken.None).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during room teardown.
        }
    }
}

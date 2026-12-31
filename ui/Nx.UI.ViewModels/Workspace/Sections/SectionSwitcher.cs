// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.State;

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
    private readonly RoomStateCache _cache;
    private readonly RoomCloser _closer;

    // What each section was left with, for as long as the workspace lives.
    private readonly Dictionary<WorkspaceSection, Guid> _openRooms = [];
    private readonly Dictionary<WorkspaceSection, ConversationFilterKind> _filters = [];
    private int _switches;
    private Guid _unseenRoomId;
    private bool _disposed;

    public SectionSwitcher(
        IUIDispatcher dispatcher,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        MessageComposerViewModel composer,
        ConversationListViewModel list,
        ContactsViewModel contacts,
        RoomOpener opener,
        RoomStateCache cache,
        RoomCloser closer)
    {
        _dispatcher = dispatcher;
        _navigation = navigation;
        _room = room;
        _composer = composer;
        _list = list;
        _contacts = contacts;
        _opener = opener;
        _cache = cache;
        _closer = closer;
        _navigation.PropertyChanged += this.OnNavigationChanged;
        _navigation.PropertyChanging += this.OnNavigationChanging;
        _room.PropertyChanged += this.OnRoomChanged;
        _cache.RoomList.Gone += this.Forget;
    }

    public void Dispose()
    {
        _disposed = true;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
        _navigation.PropertyChanging -= this.OnNavigationChanging;
        _room.PropertyChanged -= this.OnRoomChanged;
        _cache.RoomList.Gone -= this.Forget;
    }

    /// <summary>Somebody else decided what shows: the conversation a switch was about to open stays shut.</summary>
    public void CancelPendingOpen()
    {
        _switches++;
        _closer.DropRowsOfNoRoom();
    }

    private static bool HoldsConversations(WorkspaceSection section)
        => section is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel;

    private void OnNavigationChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection) && HoldsConversations(_navigation.ActiveSection))
        {
            _filters[_navigation.ActiveSection] = _list.ActiveFilter;
        }
    }

    // Every way a room opens passes here, so the section it belongs to remembers it. A record of the customers section
    // opens a conversation that nobody sees, and the inbox keeps the one it was left with.
    private void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ActiveRoomViewModel.ActiveRoomId))
        {
            return;
        }

        _unseenRoomId = _navigation.IsCrmSection ? _room.ActiveRoomId : Guid.Empty;
        if (!_navigation.IsCrmSection && _cache.FindRoom(_room.ActiveRoomId) is { } room)
        {
            _openRooms[room.Section] = room.RoomId;
        }
    }

    /// <summary>
    /// Leaves a conversation that only a record opened, before anything shows it: shown, it is opened as any other, and
    /// only then read.
    /// </summary>
    public void LeaveUnseenRoom()
    {
        if (_unseenRoomId != Guid.Empty && _unseenRoomId == _room.ActiveRoomId)
        {
            _closer.Leave(closeDetails: false, keepRows: true);
        }

        _unseenRoomId = Guid.Empty;
    }

    // A room that left the list is not brought back, also when it returns to the list later.
    private void Forget(Guid roomId)
    {
        foreach (WorkspaceSection section in _openRooms.Where(p => p.Value == roomId).Select(static p => p.Key).ToArray())
        {
            _ = _openRooms.Remove(section);
        }
    }

    // The remembered conversation while the member can still reach it, else the first of the list.
    private Guid RoomToOpen(WorkspaceSection section)
        => _openRooms.TryGetValue(section, out Guid roomId)
            && _cache.FindRoom(roomId) is { IsClosed: false } room
            && room.Section == section
            && (!room.IsHidden || _list.ShowHiddenConversations)
                ? roomId
                : _list.Conversations.Count > 0 ? _list.Conversations[0].RoomId : Guid.Empty;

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

        int switched = ++_switches;
        _navigation.IsMobileDetailsOpen = false;
        _composer.Panels.CloseAll();
        _navigation.IsMobileConversationOpen = false;

        // Before the section changes: a room of the other section is never shown, or typed into, under this one. Its
        // rows stay, unseen, for the frame until the next room's take their place: taking them out and putting others
        // in costs several times as much as replacing them.
        bool opens = HoldsConversations(section) && !_navigation.IsCompactLayout;
        // The phone shows the list alone, as it did.
        this.LeaveUnseenRoom();
        if (opens && _cache.FindRoom(_room.ActiveRoomId) is { } open && open.Section != section)
        {
            _closer.Leave(closeDetails: false, keepRows: true);
        }

        if (!opens)
        {
            _closer.DropRowsOfNoRoom();
        }

        if (section == WorkspaceSection.Contacts)
        {
            // The wide layout has no Me page, so a window made narrow later goes back to Me, where contacts then are.
            _navigation.ContactsOrigin = _navigation is { IsCompactLayout: true, IsInternalChatSection: true }
                ? WorkspaceSection.InternalChat
                : WorkspaceSection.PersonalMe;
        }

        _navigation.ActiveSection = section;
        if (section is WorkspaceSection.PersonalMe or WorkspaceSection.Crm)
        {
            return;
        }

        // The customer inbox comes up unfiltered; only the team chat remembers its tab.
        _list.ActiveFilter = section == WorkspaceSection.Omnichannel
            ? ConversationFilterKind.All
            : _filters.GetValueOrDefault(section, ConversationFilterKind.All);
        _list.IsStrangersFilterActive = false;
        _list.RebuildFilterTabs();
        _list.RefreshConversationList();

        if (section == WorkspaceSection.Contacts)
        {
            await _contacts.ReadForPageAsync().ConfigureAwait(true);
            return;
        }

        if (_navigation.IsCompactLayout)
        {
            _list.ClearSelection();
            _navigation.RequestListPosition();
            return;
        }

        // The row is selected before the list goes back to where it was: selecting it later would scroll to it.
        Guid shown = _room.ActiveRoomId;
        _list.Select(shown == Guid.Empty ? this.RoomToOpen(section) : shown);
        _navigation.RequestListPosition();

        // The list first: the conversation is opened once the view has drawn it.
        if (_navigation.NextFrame is { } nextFrame)
        {
            await nextFrame().ConfigureAwait(true);
        }

        // Another switch came meanwhile, and it sees to the rest.
        if (_disposed || switched != _switches)
        {
            return;
        }

        // A picked row, a tapped notification or the phone layout may have come instead.
        Guid roomId = _navigation.ActiveSection == section && !_navigation.IsCompactLayout && _room.ActiveRoomId == shown
            ? this.RoomToOpen(section)
            : Guid.Empty;
        if (roomId == Guid.Empty)
        {
            _closer.DropRowsOfNoRoom();
            return;
        }

        await this.SelectRoomFromUIAsync(roomId).ConfigureAwait(true);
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
        this.CancelPendingOpen();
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

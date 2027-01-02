// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>The conversations that the contacts lead to: direct chats, groups, and which direct chats are with strangers.</summary>
internal sealed class ContactConversations
{
    private readonly IRoomDirectoryWorkspaceSession _directory;
    private readonly RoomStateCache _cache;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ContactsViewModel _contacts;
    private readonly ConversationListViewModel _list;
    private readonly RoomOpener _opener;
    private readonly RoomCloser _closer;
    private readonly RoomActionsViewModel _roomActions;
    private readonly Action _dialogDone;

    public ContactConversations(
        IRoomDirectoryWorkspaceSession directory,
        RoomStateCache cache,
        WorkspaceNavigationViewModel navigation,
        ContactsViewModel contacts,
        ConversationListViewModel list,
        RoomOpener opener,
        RoomCloser closer,
        RoomActionsViewModel roomActions,
        Action dialogDone)
    {
        _directory = directory;
        _cache = cache;
        _navigation = navigation;
        _contacts = contacts;
        _list = list;
        _opener = opener;
        _closer = closer;
        _roomActions = roomActions;
        _dialogDone = dialogDone;
    }

    public void SyncStrangerFlags()
    {
        // The flags the store brought stand until the contacts have answered.
        if (!_contacts.IsKnown)
        {
            return;
        }

        List<ConversationRoomItem> rooms = [.. _cache.Rooms];
        bool changed = false;
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.Section == WorkspaceSection.InternalChat
                && r.Kind == ConversationKind.Direct
                && r.PeerMemberId != Guid.Empty)
            {
                bool isStranger = !_contacts.IsFriend(r.PeerMemberId);
                if (r.IsStranger != isStranger)
                {
                    rooms[i] = r with { IsStranger = isStranger };
                    changed = true;
                }
            }
        }

        if (changed)
        {
            _cache.ReplaceMetadata(rooms, _cache.QuickReplies);
        }
    }

    public async Task OpenGroupAsync(Guid roomId)
    {
        _navigation.ActiveSection = WorkspaceSection.InternalChat;
        _list.ActiveFilter = ConversationFilterKind.All;
        _list.IsStrangersFilterActive = false;
        _list.RebuildFilterTabs();
        _list.RefreshConversationList();
        await _opener.SelectAsync(roomId, false, CancellationToken.None).ConfigureAwait(true);
    }

    // The same question as in the details pane; nothing is sent from here.
    public Task LeaveGroupAsync(Guid roomId)
    {
        if (_cache.FindRoom(roomId) is { } room)
        {
            _roomActions.AskLeave(
                room,
                () =>
                {
                    _closer.Forget(roomId);
                    return Task.CompletedTask;
                });
        }

        return Task.CompletedTask;
    }

    public async Task OpenCreatedGroupAsync(ConversationRoomItem created, CancellationToken ct)
    {
        _navigation.ActiveSection = WorkspaceSection.InternalChat;
        _list.ActiveFilter = ConversationFilterKind.All;
        _list.RebuildFilterTabs();
        _list.RefreshConversationList();
        await _opener.SelectAsync(created.RoomId, false, ct).ConfigureAwait(true);
    }

    public async Task<bool> StartDirectAsync(Guid peerMemberId, Func<bool>? stillWanted = null)
    {
        ConversationRoomItem? room = await _directory.OpenDirectConversationAsync(peerMemberId).ConfigureAwait(true);
        if (room is null)
        {
            return false;
        }

        bool isStranger = _contacts.IsKnown
            ? room.PeerMemberId != Guid.Empty && !_contacts.IsFriend(room.PeerMemberId)
            : _cache.FindRoom(room.RoomId)?.IsStranger == true;
        room = room with { IsStranger = isStranger };

        if (_cache.FindRoom(room.RoomId) is null)
        {
            _cache.InsertRoom(0, room);
        }

        // The dialog that asked was closed meanwhile: the chat joins the list and nobody is moved.
        if (stillWanted?.Invoke() == false)
        {
            _list.RefreshConversationList();
            return true;
        }

        _dialogDone();
        _navigation.ActiveSection = WorkspaceSection.InternalChat;
        _list.ActiveFilter = ConversationFilterKind.All;
        _list.IsStrangersFilterActive = isStranger;
        _list.Labels.ClearFiltersCommand.Execute(null);
        _list.RebuildFilterTabs();
        _list.RefreshConversationList();
        await _opener.SelectAsync(room.RoomId, false, CancellationToken.None).ConfigureAwait(true);
        return true;
    }
}

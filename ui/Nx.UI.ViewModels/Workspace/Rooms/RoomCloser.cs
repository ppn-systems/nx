// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Takes a room that is no longer there off the workspace, and leaves no room selected when it was open.</summary>
internal sealed class RoomCloser
{
    private readonly RoomStateCache _cache;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly MessageComposerViewModel _composer;
    private readonly ConversationListViewModel _list;
    private readonly TransientNoticeViewModel _removedNotice;
    private readonly CustomerInfoViewModel _customerInfo;

    public RoomCloser(
        RoomStateCache cache,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        MessageTimelineViewModel timeline,
        MessageComposerViewModel composer,
        ConversationListViewModel list,
        TransientNoticeViewModel removedNotice,
        CustomerInfoViewModel customerInfo)
    {
        _cache = cache;
        _navigation = navigation;
        _room = room;
        _timeline = timeline;
        _composer = composer;
        _list = list;
        _removedNotice = removedNotice;
        _customerInfo = customerInfo;
    }

    // As a pushed removal, but the draft is kept: a room that is only missing from a list may come back.
    public void CloseGone(Guid roomId)
    {
        WorkspaceSection section = _room.IsOmnichannelRoom ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat;
        bool onScreen = this.IsSectionOnScreen(section);
        _composer.LeaveActiveRoom();
        this.ForgetReadRefusal(roomId);
        _cache.ForgetMessages(roomId);
        this.CloseActive(closeDetails: true);
        _composer.Drafts.Restore(Guid.Empty);
        _list.RefreshConversationList();
        if (onScreen)
        {
            _removedNotice.Show();
        }
    }

    // Never opens another room: the member did not choose one, and opening it would mark it read. A leave or delete
    // of this device picks the next room itself, when its reply arrives.
    public void DropRemoved(Guid roomId, bool byThisDevice)
    {
        // A reload may have dropped the room already, so only the open room decides.
        if (_room.ActiveRoomId != roomId)
        {
            this.Forget(roomId);
            return;
        }

        bool onScreen = this.IsSectionOnScreen(WorkspaceSection.InternalChat);
        _composer.LeaveActiveRoom();
        this.ForgetReadRefusal(roomId);
        _cache.RemoveRoom(roomId);
        _composer.Drafts.Forget(roomId);
        this.CloseActive(closeDetails: !byThisDevice);
        _list.RefreshConversationList();
        if (onScreen && !byThisDevice)
        {
            _removedNotice.Show();
        }
    }

    /// <summary>Removes a room from the list, with its draft.</summary>
    public void Forget(Guid roomId)
    {
        this.ForgetReadRefusal(roomId);
        _cache.RemoveRoom(roomId);
        _composer.Drafts.Forget(roomId);
        _list.RefreshConversationList();
    }

    /// <inheritdoc cref="RoomReadMarker.ForgetRefusal" />
    public void ForgetReadRefusal(Guid roomId) => _timeline.ReadMarker.ForgetRefusal(roomId);

    // The open room is left with its draft kept, and the composer holds nothing of it.
    public void Leave(bool closeDetails, bool keepRows = false)
    {
        _composer.LeaveActiveRoom();
        this.CloseActive(closeDetails, keepRows);
        _composer.Drafts.Restore(Guid.Empty);
    }

    // Rows kept of a room that was left go when no other room takes their place.
    public void DropRowsOfNoRoom()
    {
        if (_room.ActiveRoomId == Guid.Empty)
        {
            _timeline.ClearRows();
        }
    }

    // Leaves no room selected and nothing of the closed one on screen.
    public void CloseActive(bool closeDetails, bool keepRows = false)
    {
        if (closeDetails)
        {
            _navigation.IsMobileDetailsOpen = false;
            _navigation.IsDetailsPaneOpen = false;
        }

        _navigation.IsMobileConversationOpen = false;
        _cache.SetActiveMembers([]);
        _room.Clear();
        _customerInfo.Clear();
        _timeline.History.SetRoom(null);
        _timeline.SharedMedia.Rebuild(Guid.Empty);
        _timeline.InChatSearch.Reset();
        if (!keepRows)
        {
            _timeline.ClearRows();
        }

        _composer.Autocomplete.ChannelMentionPicker.SetConversation(Guid.Empty);
    }

    private bool IsSectionOnScreen(WorkspaceSection section)
        => _navigation.ActiveSection == section
            && (!_navigation.IsCompactLayout || _navigation.IsMobileConversationOpen);
}

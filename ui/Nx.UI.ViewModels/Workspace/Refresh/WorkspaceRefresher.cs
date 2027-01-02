// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Refresh;

/// <summary>Brings the panes up to date after a change that touches more than one: a room's facts, the member's rights, labels, the language.</summary>
internal sealed class WorkspaceRefresher : IDisposable
{
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly MessageComposerViewModel _composer;
    private readonly CustomerInfoViewModel _customerInfo;
    private readonly OmnichannelActions _omnichannel;
    private readonly ConversationListViewModel _list;
    private readonly ContactsViewModel _contacts;

    public WorkspaceRefresher(
        RoomStateCache cache,
        LocalizationService localization,
        ActiveRoomViewModel room,
        MessageTimelineViewModel timeline,
        MessageComposerViewModel composer,
        CustomerInfoViewModel customerInfo,
        OmnichannelActions omnichannel,
        ConversationListViewModel list,
        ContactsViewModel contacts)
    {
        _cache = cache;
        _loc = localization;
        _room = room;
        _timeline = timeline;
        _composer = composer;
        _customerInfo = customerInfo;
        _omnichannel = omnichannel;
        _list = list;
        _contacts = contacts;

        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    public void Dispose() => _loc.LocaleChanged -= this.OnLocaleChanged;

    public void OnRoomPreferencesApplied()
    {
        _room.NotifyMuteStateChanged();
        _list.RefreshConversationList();
        bool blocked = _room.IsRoomSharingBlocked(_room.ActiveRoomId);
        this.NotifySharingBlockedSurfaces();
        _room.RoomActions.SharingBlocked.IsBlocked = _cache.FindRoom(_room.ActiveRoomId)?.IsSharingBlocked ?? false;
        if (_timeline.TimelineEntries.OfType<MessageEntryViewModel>().Any(e => e.IsSharingBlocked != blocked))
        {
            if (_cache.FindRoom(_room.ActiveRoomId) is { } room)
            {
                _timeline.RebuildTimeline(room);
            }
        }
    }

    private void NotifySharingBlockedSurfaces()
    {
        _room.NotifySharingBlockedChanged();
        _timeline.SharedMedia.NotifySharingBlockedChanged();
        _timeline.RefreshPhotoViewerSharing();
    }

    public void UpdateCachedRoom(ConversationRoomItem updated)
    {
        bool wasBlocked = _room.IsRoomSharingBlocked(updated.RoomId);
        _cache.UpdateRoom(updated);
        this.NotifySharingBlockedSurfaces();
        if (updated.RoomId == _room.ActiveRoomId && wasBlocked != _room.IsRoomSharingBlocked(updated.RoomId))
        {
            _timeline.RebuildTimeline(updated);
        }
    }

    public void ApplyRoomManagementSaved(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        if (updated.RoomId == _room.ActiveRoomId)
        {
            _timeline.RebuildTimeline(updated);
        }
    }

    public void ApplyRoomHistoryCleared(ConversationRoomItem room)
    {
        // room is the row as it was when the member was asked: what came after stays, as do sends with no sequence.
        IReadOnlyList<Guid> cleared = _cache.ClearUpTo(room.RoomId, room.LastSeq);
        _timeline.WithdrawPhotos(room.RoomId);
        _timeline.DropHidden(room.RoomId, room.LastSeq, cleared);
    }

    public void OnOmnichannelPermissionsApplied()
    {
        _list.OmnichannelLabels.CanManage = _omnichannel.Permissions.CanAssign;
        _room.NotifyMarkerRightsChanged();
        _composer.NotifyPermissionsChanged();
        _timeline.RefreshShownFriendInvites();
        if (_cache.FindRoom(_room.ActiveRoomId) is { Section: WorkspaceSection.Omnichannel } activeRoom)
        {
            _timeline.RebuildTimeline(activeRoom);
        }
    }

    public void OnPersonalLabelsOrFiltersChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null && room.Section != WorkspaceSection.Omnichannel)
        {
            _room.QuickLabels.Rebuild(room);
        }

        _list.RefreshConversationList();
    }

    public void OnOmnichannelLabelsOrFiltersChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null && room.Section == WorkspaceSection.Omnichannel)
        {
            _room.QuickLabels.Rebuild(room);
        }

        _list.RefreshConversationList();
    }

    public IReadOnlyList<ConversationRoomItem> GetRoomsForSection(WorkspaceSection section)
    {
        List<ConversationRoomItem> filtered = [];
        for (int i = 0; i < _cache.Rooms.Count; i++)
        {
            if (_cache.Rooms[i].Section == section)
            {
                filtered.Add(_cache.Rooms[i]);
            }
        }

        return filtered;
    }

    private void OnLocaleChanged()
    {
        _list.Labels.NotifyLocaleChanged();
        _list.OmnichannelLabels.NotifyLocaleChanged();
        _contacts.RebuildViews();
        _room.NotifyLocaleChanged();
        _composer.NotifyLocaleChanged();
        _timeline.NotifyLocaleChanged();

        _list.RebuildFilterTabs();
        _list.RefreshConversationList();
        _customerInfo.OmnichannelAssignment.RefreshLocalizedText();
        _customerInfo.PhoneDuplicates.RefreshLocalizedText();
        _room.GroupParticipants.RefreshLocalizedText();
        _timeline.History.RefreshLocalizedText();
        _composer.Autocomplete.ChannelMentionPicker.RefreshLocalizedText();

        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null)
        {
            _room.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);
            _timeline.RebuildTimeline(room);
        }
    }
}

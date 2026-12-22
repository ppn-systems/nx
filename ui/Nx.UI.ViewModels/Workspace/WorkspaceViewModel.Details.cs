// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Mutual groups shared with the peer of the active 1-1 direct chat.</summary>
    public ObservableRangeList<ConversationRoomItem> MutualGroups { get; } = [];

    /// <summary>Quick-assign conversation label toggles for the active room.</summary>
    public ObservableRangeList<QuickLabelAssignmentItemViewModel> QuickRoomLabels { get; } = [];

    /// <summary>True when the active room is a group/channel (not a 1-1 direct chat).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirectRoom))]
    public partial bool IsGroupOrChannel { get; set; }

    partial void OnIsGroupOrChannelChanged(bool value)
    {
        _ = value;
        this.DetailsDrawer.NotifyRoomKindChanged();
    }

    /// <summary>True when the active room is a 1-1 direct chat.</summary>
    public bool IsDirectRoom => !this.IsGroupOrChannel && !this.IsOmnichannelRoom;

    /// <summary>True when the caller is Owner or Admin of the active room.</summary>
    [ObservableProperty]
    public partial bool CanManageActiveRoom { get; set; }

    /// <summary>True when the caller may edit the group's name/avatar or open the peer's profile.</summary>
    [ObservableProperty]
    public partial bool CanEditActiveRoomInfo { get; set; }

    /// <summary>Decoded S3 avatar bytes for the active room or peer.</summary>
    [ObservableProperty]
    public partial byte[]? ActiveRoomAvatarBytes { get; set; }

    /// <summary>True when notifications are muted for the active room.</summary>
    public bool IsActiveRoomMuted => _cache.FindRoom(this.ActiveRoomId) is { } room && RoomMuteState.IsActive(room, _time.GetUtcNow());

    private void OnRoomMuteStateChanged()
    {
        this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));
        this.RoomActions.IsPinned = _cache.FindRoom(this.ActiveRoomId)?.IsPinned ?? this.RoomActions.IsPinned;
        this.RoomActions.IsHidden = _cache.FindRoom(this.ActiveRoomId)?.IsHidden ?? this.RoomActions.IsHidden;
        this.RefreshConversationList();
    }

    /// <summary>Formatted mutual group count label.</summary>
    [ObservableProperty]
    public partial string ActiveRoomMutualGroupsCountText { get; set; } = string.Empty;

    /// <summary>True when hidden conversations are visible in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowHiddenConversations { get; set; }

    partial void OnShowHiddenConversationsChanged(bool value)
    {
        _ = value;
        this.RefreshConversationList();
    }

    [RelayCommand]
    private void ToggleShowHiddenConversations()
        => this.ShowHiddenConversations = !this.ShowHiddenConversations;

    [RelayCommand]
    private async Task OpenMutualGroupAsync(Guid roomId)
    {
        if (roomId != Guid.Empty)
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
    }

    private async Task RefreshRoomDetailsAsync(
        ConversationRoomItem room,
        IReadOnlyList<ConversationMemberItem> members,
        CancellationToken ct)
    {
        this.DetailsDrawer.SubPane = DetailsSubPane.Overview;
        this.IsGroupOrChannel = room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel;
        this.RoomActions.IsPinned = room.IsPinned;
        this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));
        this.RoomActions.IsHidden = room.IsHidden;
        this.RoomActions.DisappearingSeconds = room.DisappearingSeconds;
        this.RoomActions.SharingBlocked.IsBlocked = room.IsSharingBlocked;
        this.RoomActions.NotifyLevel.Refresh();

        bool callerIsAdmin = false;
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].MemberId == this.Account.MemberId
                && members[i].Role is RoomMemberRole.Owner or RoomMemberRole.Moderator)
            {
                callerIsAdmin = true;
                break;
            }
        }

        this.CanManageActiveRoom = this.IsGroupOrChannel && callerIsAdmin;
        this.RoomActions.SharingBlocked.Refresh();
        this.CanEditActiveRoomInfo = room.Section == WorkspaceSection.Omnichannel
            ? this.CanEditCustomerInfo
            : !this.IsGroupOrChannel
                || callerIsAdmin
                || (room.MemberPermissions & RoomMemberPermissions.ChangeNameAndAvatar) != 0;

        this.RoomMembers.ShowCount(room.MemberCount, members.Count);
        this.Management.Load(room);
        this.RoomMembers.Rebuild(members, callerIsAdmin);
        this.RebuildQuickRoomLabelsFromManager(room);
        await this.RefreshOmnichannelDetailsAsync(room, ct).ConfigureAwait(true);
        this.SharedMedia.Rebuild(room.RoomId);
        this.InChatSearch.Reset();
        await this.Board.ReloadAsync(room.RoomId, ct).ConfigureAwait(true);

        if (!this.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            IReadOnlyList<ConversationRoomItem> mutual = await _session.LoadMutualGroupsAsync(room.PeerMemberId, ct).ConfigureAwait(true);
            this.MutualGroups.ReplaceAll(mutual);
            this.ActiveRoomMutualGroupsCountText = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1}", mutual.Count, _loc.DetailsMutualGroupsHeaderTitle);
        }
        else
        {
            this.MutualGroups.Clear();
            this.ActiveRoomMutualGroupsCountText = string.Empty;
        }

        this.ActiveRoomAvatarBytes = null;
        if (room.AvatarObjectId != Guid.Empty)
        {
            Guid avatarRoomId = room.RoomId;
            if (_avatars.TryGet(room.AvatarObjectId, out byte[]? memo) && memo is not null)
            {
                this.ApplyActiveRoomAvatar(avatarRoomId, memo);
            }
            else
            {
                this.RequestAvatar(room.AvatarObjectId, bytes => this.ApplyActiveRoomAvatar(avatarRoomId, bytes));
            }
        }
    }

    private void RebuildQuickRoomLabelsFromManager(ConversationRoomItem room)
    {
        ConversationLabelManagerViewModel manager = room.Section == WorkspaceSection.Omnichannel
            ? this.OmnichannelLabels
            : this.Labels;

        List<QuickLabelAssignmentItemViewModel> allOptions = new(manager.Items.Count);
        for (int i = 0; i < manager.Items.Count; i++)
        {
            ConversationLabelOptionViewModel label = manager.Items[i];
            bool assigned = ContainsGuid(label.RoomIds, room.RoomId);
            allOptions.Add(new QuickLabelAssignmentItemViewModel(
                label.LabelId,
                label.Name,
                label.ColorIndex,
                assigned,
                this.ToggleRoomLabelCoreAsync));
        }

        this.QuickRoomLabels.ReplaceAll(allOptions);
    }

    private static bool ContainsGuid(IReadOnlyList<Guid> list, Guid target)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == target)
            {
                return true;
            }
        }

        return false;
    }

    private async Task ToggleRoomLabelCoreAsync(Guid labelId)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        bool isOmnichannel = room.Section == WorkspaceSection.Omnichannel;
        if (isOmnichannel && !this.CanHandleOmnichannel)
        {
            this.FailOmnichannelAction(OpStatus.Forbidden, OmnichannelErrorKind.General);
            this.RebuildQuickRoomLabelsFromManager(room);
            return;
        }

        List<Guid> assignedIds = [];
        List<(QuickLabelAssignmentItemViewModel Item, bool WasAssigned)> previous = new(this.QuickRoomLabels.Count);
        for (int i = 0; i < this.QuickRoomLabels.Count; i++)
        {
            QuickLabelAssignmentItemViewModel item = this.QuickRoomLabels[i];
            previous.Add((item, item.IsAssigned));
            if (item.LabelId == labelId)
            {
                item.IsAssigned = !item.IsAssigned;
            }

            if (item.IsAssigned)
            {
                assignedIds.Add(item.LabelId);
            }
        }

        if (isOmnichannel)
        {
            this.OmnichannelErrorText = string.Empty;
            OpStatus status = await _session.SetOmnichannelRoomLabelsAsync(room.RoomId, assignedIds).ConfigureAwait(true);
            if (status == OpStatus.Ok)
            {
                IReadOnlyList<ConversationLabelItem> refreshed = await _session.LoadOmnichannelLabelsAsync().ConfigureAwait(true);
                this.OmnichannelLabels.ApplyLabels(refreshed);
            }
            else
            {
                RestoreAssignments(previous);
                this.FailOmnichannelAction(status, OmnichannelErrorKind.Tag);
            }
        }
        else
        {
            OpStatus status = Composer.ComposerLimits.SelectionFits(assignedIds.Count, Composer.ComposerLimits.MaxLabelsPerRoom) ? await _session.SetRoomLabelsAsync(room.RoomId, assignedIds).ConfigureAwait(true) : OpStatus.Invalid;
            if (status == OpStatus.Ok)
            {
                IReadOnlyList<ConversationLabelItem> refreshed = await _session.LoadLabelsAsync().ConfigureAwait(true);
                this.Labels.ApplyLabels(refreshed);
            }
            else
            {
                RestoreAssignments(previous);
            }
        }
    }

    private static void RestoreAssignments(List<(QuickLabelAssignmentItemViewModel Item, bool WasAssigned)> previous)
    {
        for (int i = 0; i < previous.Count; i++)
        {
            previous[i].Item.IsAssigned = previous[i].WasAssigned;
        }
    }

    private void ApplyRoomManagementSaved(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        this.RebuildTimeline(updated);
    }

    private void ApplyRoomHistoryCleared(ConversationRoomItem room)
    {
        _cache.SetRoomMessages(room.RoomId, []);
        this.RebuildTimeline(room);
        this.SharedMedia.Rebuild(room.RoomId);
    }

    private async Task OpenMemberProfileCoreAsync(Guid memberId)
    {
        if (_onOpenMemberProfile is not null && memberId != Guid.Empty)
        {
            await _onOpenMemberProfile(memberId).ConfigureAwait(true);
        }
    }

    private async Task RemoveActiveRoomFromListAsync(Guid roomId)
    {
        _cache.RemoveRoom(roomId);
        this.RefreshConversationList();
        if (this.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
        else
        {
            this.ActiveRoomId = Guid.Empty;
            this.GroupParticipants.SetConversation(Guid.Empty, false);
            this.History.SetRoom(null);
            this.ChannelMentionPicker.SetConversation(Guid.Empty);
            this.TimelineEntries.Clear();
        }
    }
}

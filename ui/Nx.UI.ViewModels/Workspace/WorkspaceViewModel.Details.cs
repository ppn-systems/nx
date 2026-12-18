// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Mutual groups shared with the peer of the active 1-1 direct chat.</summary>
    public ObservableRangeList<ConversationRoomItem> MutualGroups { get; } = [];

    /// <summary>Quick-assign conversation label toggles for the active room.</summary>
    public ObservableRangeList<QuickLabelAssignmentItemViewModel> QuickRoomLabels { get; } = [];

    /// <summary>Active sub-pane inside the right details drawer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsOverview))]
    [NotifyPropertyChangedFor(nameof(IsDetailsMembers))]
    [NotifyPropertyChangedFor(nameof(IsDetailsManageGroup))]
    [NotifyPropertyChangedFor(nameof(IsDetailsBoard))]
    [NotifyPropertyChangedFor(nameof(IsDetailsPhotosVideos))]
    [NotifyPropertyChangedFor(nameof(IsDetailsFiles))]
    [NotifyPropertyChangedFor(nameof(IsDetailsLinks))]
    [NotifyPropertyChangedFor(nameof(IsDetailsMutualGroups))]
    [NotifyPropertyChangedFor(nameof(IsDetailsSearchInChat))]
    [NotifyPropertyChangedFor(nameof(HasDetailsBackButton))]
    [NotifyPropertyChangedFor(nameof(DetailsHeaderTitle))]
    public partial DetailsSubPane ActiveDetailsSubPane { get; set; } = DetailsSubPane.Overview;

    /// <summary>True when viewing the main overview pane.</summary>
    public bool IsDetailsOverview => this.ActiveDetailsSubPane == DetailsSubPane.Overview;

    /// <summary>True when viewing the <c>&lt; Members</c> sub-pane.</summary>
    public bool IsDetailsMembers => this.ActiveDetailsSubPane == DetailsSubPane.Members;

    /// <summary>True when viewing the <c>&lt; Manage group</c> sub-pane.</summary>
    public bool IsDetailsManageGroup => this.ActiveDetailsSubPane == DetailsSubPane.ManageGroup;

    /// <summary>True when viewing the <c>&lt; Board</c> sub-pane.</summary>
    public bool IsDetailsBoard => this.ActiveDetailsSubPane == DetailsSubPane.Board;

    /// <summary>True when viewing the <c>&lt; Photos/Videos</c> sub-pane.</summary>
    public bool IsDetailsPhotosVideos => this.ActiveDetailsSubPane == DetailsSubPane.PhotosVideos;

    /// <summary>True when viewing the <c>&lt; Files</c> sub-pane.</summary>
    public bool IsDetailsFiles => this.ActiveDetailsSubPane == DetailsSubPane.Files;

    /// <summary>True when viewing the <c>&lt; Links</c> sub-pane.</summary>
    public bool IsDetailsLinks => this.ActiveDetailsSubPane == DetailsSubPane.Links;

    /// <summary>True when viewing the <c>&lt; Mutual groups</c> sub-pane.</summary>
    public bool IsDetailsMutualGroups => this.ActiveDetailsSubPane == DetailsSubPane.MutualGroups;

    /// <summary>True when viewing the <c>Search in chat</c> sub-pane.</summary>
    public bool IsDetailsSearchInChat => this.ActiveDetailsSubPane == DetailsSubPane.SearchInChat;

    /// <summary>True when a sub-pane back button should appear in the drawer header.</summary>
    public bool HasDetailsBackButton => this.ActiveDetailsSubPane != DetailsSubPane.Overview || this.IsCompactLayout;

    /// <summary>Localized header title for the right details drawer.</summary>
    public string DetailsHeaderTitle => this.ActiveDetailsSubPane switch
    {
        DetailsSubPane.Members => _loc.DetailsMembersHeaderTitle,
        DetailsSubPane.ManageGroup => _loc.DetailsManageGroupHeaderTitle,
        DetailsSubPane.Board => _loc.DetailsGroupBoardHeaderTitle,
        DetailsSubPane.PhotosVideos => _loc.DetailsMediaHeaderTitle,
        DetailsSubPane.Files => _loc.DetailsFilesHeaderTitle,
        DetailsSubPane.Links => _loc.DetailsLinksHeaderTitle,
        DetailsSubPane.MutualGroups => _loc.DetailsMutualGroupsHeaderTitle,
        DetailsSubPane.SearchInChat => _loc.DetailsSearchChatHeaderTitle,
        DetailsSubPane.Overview or _ => this.IsCompactLayout
            ? _loc.MobileDetailsInfoHeader
            : (this.IsOmnichannelRoom
                ? _loc.OmnichannelCustomerInfoHeaderTitle
                : (this.IsDirectRoom ? _loc.ConversationInfoHeaderTitle : _loc.GroupInfoHeaderTitle)),
    };

    /// <summary>True when the active room is a group/channel (not a 1-1 direct chat).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirectRoom))]
    [NotifyPropertyChangedFor(nameof(DetailsHeaderTitle))]
    public partial bool IsGroupOrChannel { get; set; }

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
    [ObservableProperty]
    public partial bool IsActiveRoomMuted { get; set; }

    /// <summary>Formatted mutual group count label.</summary>
    [ObservableProperty]
    public partial string ActiveRoomMutualGroupsCountText { get; set; } = string.Empty;

    /// <summary>True when hidden conversations are visible in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowHiddenConversations { get; set; }

    /// <summary>True when the Group member overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsMembersSectionExpanded { get; set; } = true;

    /// <summary>True when the Group board overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsBoardSectionExpanded { get; set; } = true;

    /// <summary>True when the Photos/Videos overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsPhotosVideosSectionExpanded { get; set; } = true;

    /// <summary>True when the File overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsFilesSectionExpanded { get; set; } = true;

    /// <summary>True when the Link overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsLinksSectionExpanded { get; set; } = true;

    /// <summary>True when the Privacy settings overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsPrivacySectionExpanded { get; set; } = true;

    partial void OnShowHiddenConversationsChanged(bool value)
    {
        _ = value;
        this.RefreshConversationList();
    }

    [RelayCommand]
    private void DetailsBack()
    {
        if (this.ActiveDetailsSubPane != DetailsSubPane.Overview)
        {
            this.ActiveDetailsSubPane = DetailsSubPane.Overview;
            return;
        }

        if (this.IsCompactLayout)
        {
            this.IsMobileDetailsOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleMembersSection() => this.IsMembersSectionExpanded = !this.IsMembersSectionExpanded;

    [RelayCommand]
    private void ToggleBoardSection() => this.IsBoardSectionExpanded = !this.IsBoardSectionExpanded;

    [RelayCommand]
    private void TogglePhotosVideosSection() => this.IsPhotosVideosSectionExpanded = !this.IsPhotosVideosSectionExpanded;

    [RelayCommand]
    private void ToggleFilesSection() => this.IsFilesSectionExpanded = !this.IsFilesSectionExpanded;

    [RelayCommand]
    private void ToggleLinksSection() => this.IsLinksSectionExpanded = !this.IsLinksSectionExpanded;

    [RelayCommand]
    private void TogglePrivacySection() => this.IsPrivacySectionExpanded = !this.IsPrivacySectionExpanded;

    [RelayCommand]
    private void OpenSearchInChat()
    {
        this.IsDetailsPaneOpen = true;
        if (this.IsCompactLayout)
        {
            this.IsMobileDetailsOpen = true;
        }

        this.ActiveDetailsSubPane = DetailsSubPane.SearchInChat;
    }

    [RelayCommand]
    private void OpenMembersPane()
    {
        this.IsDetailsPaneOpen = true;
        if (this.IsCompactLayout)
        {
            this.IsMobileDetailsOpen = true;
        }

        this.ActiveDetailsSubPane = DetailsSubPane.Members;
    }

    [RelayCommand]
    private void OpenManageGroupPane()
    {
        if (!this.CanManageActiveRoom)
        {
            return;
        }

        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.ManageGroup;
    }

    [RelayCommand]
    private void OpenBoardPane()
    {
        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.Board;
    }

    [RelayCommand]
    private void OpenPhotosVideosPane()
    {
        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.PhotosVideos;
    }

    [RelayCommand]
    private void OpenFilesPane()
    {
        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.Files;
    }

    [RelayCommand]
    private void OpenLinksPane()
    {
        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.Links;
    }

    [RelayCommand]
    private void OpenMutualGroupsPane()
    {
        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.MutualGroups;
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
        this.ActiveDetailsSubPane = DetailsSubPane.Overview;
        this.IsGroupOrChannel = room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel;
        this.RoomActions.IsPinned = room.IsPinned;
        this.IsActiveRoomMuted = room.IsMuted;
        this.RoomActions.IsHidden = room.IsHidden;
        this.RoomActions.DisappearingSeconds = room.DisappearingSeconds;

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
            this.ActiveRoomMutualGroupsCountText = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0} {1}",
                mutual.Count,
                _loc.DetailsMutualGroupsHeaderTitle);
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
            OpStatus status = await _session.SetRoomLabelsAsync(room.RoomId, assignedIds).ConfigureAwait(true);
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
            this.TimelineEntries.Clear();
        }
    }
}

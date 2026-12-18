// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private bool _suppressManagementSave;

    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    /// <summary>Room members rendered in the <c>&lt; Members</c> sub-pane.</summary>
    public ObservableRangeList<RoomMemberEntryViewModel> DetailedRoomMembers { get; } = [];

    /// <summary>Notes and reminders rendered in the <c>&lt; Board</c> sub-pane.</summary>
    public ObservableRangeList<RoomBoardEntryViewModel> RoomBoardItems { get; } = [];

    /// <summary>All shared photos and videos in the active room.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> SharedPhotosVideos { get; } = [];

    /// <summary>Up to 4 recent photos/videos shown in the overview section.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> SharedPhotosVideosPreview { get; } = [];

    /// <summary>All shared document files in the active room.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> SharedFiles { get; } = [];

    /// <summary>Up to 3 recent files shown in the overview section.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> SharedFilesPreview { get; } = [];

    /// <summary>All shared HTTP/HTTPS links extracted from messages in the active room.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> SharedLinks { get; } = [];

    /// <summary>Up to 3 recent links shown in the overview section.</summary>
    public ObservableRangeList<SharedMediaEntryViewModel> SharedLinksPreview { get; } = [];

    /// <summary>Mutual groups shared with the peer of the active 1-1 direct chat.</summary>
    public ObservableRangeList<ConversationRoomItem> MutualGroups { get; } = [];

    /// <summary>Search hits returned inside the <c>Search in chat</c> sub-pane.</summary>
    public ObservableRangeList<RoomSearchHitViewModel> InChatSearchResults { get; } = [];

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

    /// <summary>True when the active room is pinned in the sidebar.</summary>
    [ObservableProperty]
    public partial bool IsActiveRoomPinned { get; set; }

    /// <summary>True when notifications are muted for the active room.</summary>
    [ObservableProperty]
    public partial bool IsActiveRoomMuted { get; set; }

    /// <summary>True when the active room is hidden from the default sidebar list.</summary>
    [ObservableProperty]
    public partial bool IsActiveRoomHidden { get; set; }

    /// <summary>Disappearing message interval in seconds (<c>0</c> = Never).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveRoomDisappearingText))]
    public partial int ActiveRoomDisappearingSeconds { get; set; }

    /// <summary>Localized disappearing messages label.</summary>
    public string ActiveRoomDisappearingText => this.ActiveRoomDisappearingSeconds switch
    {
        86400 => _loc.Disappearing1DayOption,
        604800 => _loc.Disappearing7DaysOption,
        2592000 => _loc.Disappearing30DaysOption,
        _ => _loc.DisappearingNeverOption,
    };

    /// <summary>Formatted member count label (<c>N members</c>).</summary>
    [ObservableProperty]
    public partial string ActiveRoomMemberCountText { get; set; } = string.Empty;

    /// <summary>Formatted mutual group count label.</summary>
    [ObservableProperty]
    public partial string ActiveRoomMutualGroupsCountText { get; set; } = string.Empty;

    /// <summary>True when shared photos or videos exist.</summary>
    [ObservableProperty]
    public partial bool HasSharedPhotosVideos { get; set; }

    /// <summary>True when shared files exist.</summary>
    [ObservableProperty]
    public partial bool HasSharedFiles { get; set; }

    /// <summary>True when shared links exist.</summary>
    [ObservableProperty]
    public partial bool HasSharedLinks { get; set; }

    /// <summary>True when hidden conversations are visible in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowHiddenConversations { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to edit group name/avatar.</summary>
    [ObservableProperty]
    public partial bool AllowChangeGroupInfo { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to pin messages.</summary>
    [ObservableProperty]
    public partial bool AllowPinMessages { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to create board notes.</summary>
    [ObservableProperty]
    public partial bool AllowCreateNotes { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to send messages.</summary>
    [ObservableProperty]
    public partial bool AllowSendMessages { get; set; } = true;

    /// <summary>Manage-group switch: highlight Owner/Admin messages with a key badge.</summary>
    [ObservableProperty]
    public partial bool HighlightAdminMessages { get; set; } = true;

    /// <summary>Manage-group switch: allow newly added members to read prior messages.</summary>
    [ObservableProperty]
    public partial bool AllowNewMemberHistory { get; set; } = true;

    /// <summary>New board item title input.</summary>
    [ObservableProperty]
    public partial string NewBoardItemTitle { get; set; } = string.Empty;

    /// <summary>New board item content input.</summary>
    [ObservableProperty]
    public partial string NewBoardItemContent { get; set; } = string.Empty;

    /// <summary>True when creating a reminder instead of a note.</summary>
    [ObservableProperty]
    public partial bool NewBoardItemIsReminder { get; set; }

    /// <summary>In-chat search keyword.</summary>
    [ObservableProperty]
    public partial string InChatSearchQuery { get; set; } = string.Empty;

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

    partial void OnAllowChangeGroupInfoChanged(bool value) => this.TriggerManagementSave();
    partial void OnAllowPinMessagesChanged(bool value) => this.TriggerManagementSave();
    partial void OnAllowCreateNotesChanged(bool value) => this.TriggerManagementSave();
    partial void OnAllowSendMessagesChanged(bool value) => this.TriggerManagementSave();
    partial void OnHighlightAdminMessagesChanged(bool value) => this.TriggerManagementSave();
    partial void OnAllowNewMemberHistoryChanged(bool value) => this.TriggerManagementSave();

    private void TriggerManagementSave()
    {
        if (!_suppressManagementSave)
        {
            _ = this.SaveRoomManagementAsync();
        }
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

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SetDisappearingMessagesAsync(int seconds)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || seconds < 0)
        {
            return;
        }

        OpStatus status = await _session.UpdateRoomManagementAsync(
            room.RoomId,
            room.MemberPermissions,
            room.HighlightAdminMessages,
            room.AllowNewMemberHistory,
            seconds).ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            _cache.UpdateRoom(room with { DisappearingSeconds = seconds });
            this.ActiveRoomDisappearingSeconds = seconds;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task TogglePinConversationAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        bool nextPinned = !room.IsPinned;
        long mutedUntilMs = MuteTimestampCodec.ToWireUnixMs(room.MutedUntilUtc);
        OpStatus status = await _session
            .SetRoomPreferenceAsync(room.RoomId, nextPinned, mutedUntilMs, room.IsHidden)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            _cache.UpdateRoom(room with { IsPinned = nextPinned });
            this.IsActiveRoomPinned = nextPinned;
            this.RefreshConversationList();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ToggleHideConversationAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        bool nextHidden = !room.IsHidden;
        long mutedUntilMs = MuteTimestampCodec.ToWireUnixMs(room.MutedUntilUtc);
        OpStatus status = await _session
            .SetRoomPreferenceAsync(room.RoomId, room.IsPinned, mutedUntilMs, nextHidden)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            _cache.UpdateRoom(room with { IsHidden = nextHidden });
            this.IsActiveRoomHidden = nextHidden;
            this.RefreshConversationList();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ClearRoomHistoryAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        OpStatus status = await _session.ClearRoomHistoryAsync(room.RoomId, room.LastSeq).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            _cache.SetRoomMessages(room.RoomId, []);
            this.RebuildTimeline(room);
            this.RebuildSharedMediaCollections(room);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LeaveActiveRoomAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Kind == ConversationKind.Direct)
        {
            return;
        }

        OpStatus status = await _session.LeaveRoomAsync(room.RoomId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.RemoveActiveRoomFromListAsync(room.RoomId).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task DeleteActiveRoomAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !this.CanManageActiveRoom)
        {
            return;
        }

        OpStatus status = await _session.DeleteRoomAsync(room.RoomId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.RemoveActiveRoomFromListAsync(room.RoomId).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CreateBoardItemAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        string title = (this.NewBoardItemTitle ?? string.Empty).Trim();
        string content = (this.NewBoardItemContent ?? string.Empty).Trim();
        if (room is null || (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(content)))
        {
            return;
        }

        RoomBoardItemKind kind = this.NewBoardItemIsReminder ? RoomBoardItemKind.Reminder : RoomBoardItemKind.Note;
        DateTimeOffset? dueAt = this.NewBoardItemIsReminder ? _time.GetUtcNow().AddHours(2) : null;
        (OpStatus status, RoomBoardEntryItem? item) = await _session
            .UpsertRoomBoardItemAsync(Guid.Empty, room.RoomId, kind, title, content, dueAt, isPinned: true)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok && item is not null)
        {
            this.NewBoardItemTitle = string.Empty;
            this.NewBoardItemContent = string.Empty;
            await this.ReloadBoardItemsAsync(room.RoomId).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ExecuteInChatSearchAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        IReadOnlyList<ChatMessageItem> hits = await _session
            .SearchRoomMessagesAsync(room.RoomId, this.InChatSearchQuery, null, null, null)
            .ConfigureAwait(true);

        List<RoomSearchHitViewModel> vms = new(hits.Count);
        for (int i = 0; i < hits.Count; i++)
        {
            ChatMessageItem hit = hits[i];
            vms.Add(new RoomSearchHitViewModel(
                hit.MessageId,
                hit.SenderName,
                hit.Body,
                RelativeTimeFormatter.FormatShort(hit.CreatedAtUtc, now, _loc),
                this.JumpToMessage));
        }

        this.InChatSearchResults.ReplaceAll(vms);
    }

    private async Task RefreshRoomDetailsAsync(
        ConversationRoomItem room,
        IReadOnlyList<ConversationMemberItem> members,
        CancellationToken ct)
    {
        this.ActiveDetailsSubPane = DetailsSubPane.Overview;
        this.IsGroupOrChannel = room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel;
        this.IsActiveRoomPinned = room.IsPinned;
        this.IsActiveRoomMuted = room.IsMuted;
        this.IsActiveRoomHidden = room.IsHidden;
        this.ActiveRoomDisappearingSeconds = room.DisappearingSeconds;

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

        int memberCount = Math.Max(room.MemberCount, members.Count);
        this.ActiveRoomMemberCountText = _loc.FormatMemberCount(memberCount);

        _suppressManagementSave = true;
        try
        {
            this.AllowChangeGroupInfo = (room.MemberPermissions & RoomMemberPermissions.ChangeNameAndAvatar) != 0;
            this.AllowPinMessages = (room.MemberPermissions & RoomMemberPermissions.PinMessagesAndNotes) != 0;
            this.AllowCreateNotes = (room.MemberPermissions & RoomMemberPermissions.CreateNotesAndReminders) != 0;
            this.AllowSendMessages = (room.MemberPermissions & RoomMemberPermissions.SendMessages) != 0;
            this.HighlightAdminMessages = room.HighlightAdminMessages;
            this.AllowNewMemberHistory = room.AllowNewMemberHistory;
        }
        finally
        {
            _suppressManagementSave = false;
        }

        this.RebuildDetailedMembers(members, callerIsAdmin);
        this.RebuildQuickRoomLabelsFromManager(room);
        await this.RefreshOmnichannelDetailsAsync(room, ct).ConfigureAwait(true);
        this.RebuildSharedMediaCollections(room);

        this.InChatSearchResults.Clear();
        this.InChatSearchQuery = string.Empty;

        await this.ReloadBoardItemsAsync(room.RoomId, ct).ConfigureAwait(true);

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

    private void RebuildDetailedMembers(IReadOnlyList<ConversationMemberItem> members, bool callerIsAdmin)
    {
        List<RoomMemberEntryViewModel> entries = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            ConversationMemberItem m = members[i];
            string badge = m.Role switch
            {
                RoomMemberRole.Owner => _loc.RoleOwnerLabel,
                RoomMemberRole.Moderator => _loc.RoleModeratorLabel,
                RoomMemberRole.Member or _ => string.Empty,
            };

            bool isSelf = m.MemberId == this.Account.MemberId;
            bool isOnline = isSelf ? this.ShowSelfOnlineStatus && m.IsOnline : m.IsOnline;
            RoomMemberEntryViewModel entry = new(
                m.MemberId,
                m.DisplayName,
                m.Role,
                badge,
                isOnline,
                isSelf,
                callerIsAdmin,
                this.OpenMemberProfileCoreAsync,
                this.SetRoomMemberRoleCoreAsync,
                this.RemoveRoomMemberCoreAsync);
            if (m.AvatarObjectId != Guid.Empty)
            {
                entry.AvatarBytes = this.TryGetAvatar(m.AvatarObjectId);
                if (entry.AvatarBytes is null)
                {
                    this.RequestAvatar(m.AvatarObjectId, b => entry.AvatarBytes = b);
                }
            }

            entries.Add(entry);
        }

        this.DetailedRoomMembers.ReplaceAll(entries);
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

    private void RebuildSharedMediaCollections(ConversationRoomItem room)
    {
        List<SharedMediaEntryViewModel> photos = [];
        List<SharedMediaEntryViewModel> files = [];
        List<SharedMediaEntryViewModel> links = [];
        DateTimeOffset now = _time.GetUtcNow();

        if (_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) && messages is not null)
        {
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                ChatMessageItem m = messages[i];
                if (m.IsRecalled)
                {
                    continue;
                }

                string ts = RelativeTimeFormatter.FormatShort(m.CreatedAtUtc, now, _loc);
                if (m.Attachment is { } att)
                {
                    SharedMediaEntryViewModel entry = new(
                        m.MessageId,
                        att.ObjectId,
                        att.FileName,
                        att.FileSizeLabel,
                        m.SenderName,
                        ts,
                        att.IsImage,
                        att.ImageBytes,
                        this.JumpToMessage,
                        this.DownloadAttachmentAsync,
                        att.IsImage ? this.OpenPhotoViewer : null);

                    if (att.IsImage)
                    {
                        photos.Add(entry);
                    }
                    else
                    {
                        files.Add(entry);
                    }
                }

                if (!string.IsNullOrWhiteSpace(m.Body))
                {
                    MatchCollection matches = UrlPattern().Matches(m.Body);
                    for (int k = 0; k < matches.Count; k++)
                    {
                        string rawUrl = matches[k].Value;
                        if (!ExternalLinkValidator.TryNormalizeExternalUri(rawUrl, out Uri? parsedUri) || parsedUri is null)
                        {
                            continue;
                        }

                        string domainLabel = !string.IsNullOrEmpty(parsedUri.Host)
                            ? parsedUri.Host
                            : m.SenderName;
                        links.Add(new SharedMediaEntryViewModel(
                            m.MessageId,
                            Guid.Empty,
                            parsedUri.OriginalString,
                            domainLabel,
                            m.SenderName,
                            ts,
                            isImage: false,
                            thumbnailBytes: null,
                            this.JumpToMessage,
                            this.DownloadAttachmentAsync,
                            onOpenExternalLink: targetUrl => this.OpenExternalUriRequested?.Invoke(targetUrl)));
                    }
                }
            }
        }

        this.SharedPhotosVideos.ReplaceAll(photos);
        this.SharedPhotosVideosPreview.ReplaceAll(photos.Count > 8 ? photos.GetRange(0, 8) : photos);
        this.HasSharedPhotosVideos = photos.Count > 0;

        this.SharedFiles.ReplaceAll(files);
        this.SharedFilesPreview.ReplaceAll(files.Count > 3 ? files.GetRange(0, 3) : files);
        this.HasSharedFiles = files.Count > 0;

        this.SharedLinks.ReplaceAll(links);
        this.SharedLinksPreview.ReplaceAll(links.Count > 3 ? links.GetRange(0, 3) : links);
        this.HasSharedLinks = links.Count > 0;
    }

    private async Task ReloadBoardItemsAsync(Guid roomId, CancellationToken ct = default)
    {
        IReadOnlyList<RoomBoardEntryItem> items = await _session.LoadRoomBoardItemsAsync(roomId, ct).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();
        List<RoomBoardEntryViewModel> vms = new(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            RoomBoardEntryItem item = items[i];
            vms.Add(new RoomBoardEntryViewModel(
                item.ItemId,
                item.Title,
                item.Content,
                item.AuthorName,
                RelativeTimeFormatter.FormatShort(item.UpdatedAtUtc, now, _loc),
                this.DeleteBoardItemCoreAsync));
        }

        this.RoomBoardItems.ReplaceAll(vms);
    }

    private async Task DeleteBoardItemCoreAsync(Guid itemId)
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        OpStatus status = await _session.DeleteRoomBoardItemAsync(this.ActiveRoomId, itemId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.ReloadBoardItemsAsync(this.ActiveRoomId).ConfigureAwait(true);
        }
    }

    private async Task SaveRoomManagementAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !this.CanManageActiveRoom)
        {
            return;
        }

        RoomMemberPermissions perms = RoomMemberPermissions.None;
        if (this.AllowChangeGroupInfo)
        {
            perms |= RoomMemberPermissions.ChangeNameAndAvatar;
        }

        if (this.AllowPinMessages)
        {
            perms |= RoomMemberPermissions.PinMessagesAndNotes;
        }

        if (this.AllowCreateNotes)
        {
            perms |= RoomMemberPermissions.CreateNotesAndReminders;
        }

        if (this.AllowSendMessages)
        {
            perms |= RoomMemberPermissions.SendMessages;
        }

        OpStatus status = await _session.UpdateRoomManagementAsync(
            room.RoomId,
            perms,
            this.HighlightAdminMessages,
            this.AllowNewMemberHistory,
            room.DisappearingSeconds).ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            ConversationRoomItem updated = room with
            {
                MemberPermissions = perms,
                HighlightAdminMessages = this.HighlightAdminMessages,
                AllowNewMemberHistory = this.AllowNewMemberHistory,
            };
            _cache.UpdateRoom(updated);
            this.RebuildTimeline(updated);
        }
    }

    private async Task OpenMemberProfileCoreAsync(Guid memberId)
    {
        if (_onOpenMemberProfile is not null && memberId != Guid.Empty)
        {
            await _onOpenMemberProfile(memberId).ConfigureAwait(true);
        }
    }

    private async Task SetRoomMemberRoleCoreAsync(Guid targetMemberId, RoomMemberRole role)
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        OpStatus status = await _session.SetRoomMemberRoleAsync(this.ActiveRoomId, targetMemberId, role).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            _ = await this.ReloadActiveRoomMembersAsync().ConfigureAwait(true);
        }
    }

    private async Task RemoveRoomMemberCoreAsync(Guid targetMemberId)
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        OpStatus status = await _session.RemoveRoomMemberAsync(this.ActiveRoomId, targetMemberId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            IReadOnlyList<ConversationMemberItem> members = await this.ReloadActiveRoomMembersAsync().ConfigureAwait(true);
            this.ActiveRoomMemberCountText = _loc.FormatMemberCount(members.Count);
        }
    }

    private async Task<IReadOnlyList<ConversationMemberItem>> ReloadActiveRoomMembersAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(this.ActiveRoomId, ct).ConfigureAwait(true);
        _cache.SetActiveMembers(members);
        this.RebuildDetailedMembers(members, this.CanManageActiveRoom);
        return members;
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

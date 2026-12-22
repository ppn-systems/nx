// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// The open room: header, kind, rights, sharing block, pinned banner, peer relationship, quick labels and mutual
/// groups, with the details-drawer child ViewModels that act on that room.
/// </summary>
public sealed partial class ActiveRoomViewModel : ObservableObject, IActiveRoomContext
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly AvatarBytesHydrator _avatars;
    private readonly Func<IOmnichannelActions> _omnichannel;
    private readonly Func<Guid, Task>? _onOpenMemberProfile;
    private readonly ConversationLabelManagerViewModel _labels;
    private readonly ConversationLabelManagerViewModel _omnichannelLabels;

    internal ActiveRoomViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        IUIDispatcher dispatcher,
        LocalizationService loc,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        WorkspacePreferenceState preferences,
        AvatarBytesHydrator avatars,
        ContactsViewModel contacts,
        ConversationLabelManagerViewModel labels,
        ConversationLabelManagerViewModel omnichannelLabels,
        IFilePickerService filePicker,
        Func<IOmnichannelActions> omnichannel,
        Func<Guid, Task>? onOpenMemberProfile)
    {
        _session = session;
        _cache = cache;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _avatars = avatars;
        _omnichannel = omnichannel;
        _onOpenMemberProfile = onOpenMemberProfile;
        _labels = labels;
        _omnichannelLabels = omnichannelLabels;
        this.Contacts = contacts;
        this.ReplyWindow = new ReplyWindowViewModel(dispatcher, loc, time);

        this.RoomMembers = new RoomMembersViewModel(
            session,
            loc,
            this,
            () => session.Account.MemberId,
            () => preferences.Current.ShowOnlineStatus,
            () => this.CanManageActiveRoom,
            this.OpenMemberProfileAsync,
            id => avatars.TryGet(id, out byte[]? bytes) ? bytes : null,
            avatars.Request,
            cache.SetActiveMembers);
        this.AddMembersModal = new AddRoomMembersModalViewModel(
            session,
            loc,
            () => cache.FindRoom(this.ActiveRoomId) is not null && this.IsGroupOrChannel,
            () => this.ActiveRoomId,
            () => session.Account.MemberId,
            () => cache.ActiveMembers,
            ct => this.RoomMembers.ReloadAndCountAsync(ct));
        this.MuteModal = new MuteConversationModalViewModel(session, loc, time, this, this.ApplyRoomMuteChanged);
        this.EditRoomProfileModal = new EditRoomProfileModalViewModel(session, loc, this, filePicker.PickImageAsync, this.ApplyRoomProfileSaved);
        this.GroupParticipants = new GroupParticipantsViewModel(session.GroupParticipantClient, loc, () => navigation.IsCompactLayout ? navigation.IsMobileDetailsOpen : navigation.IsDetailsPaneOpen);
        this.Board = new RoomBoardViewModel(session, loc, time, this);
        this.Presence = new RoomPresenceViewModel(session.Presence, this, () => cache.ActiveMembers, session.Account.MemberId, () => preferences.Current.SendTypingIndicator, dispatcher, time, loc, room => this.TimelineInvalidated?.Invoke(room));
        this.Management = new RoomManagementViewModel(
            session,
            this,
            () => this.CanManageActiveRoom,
            room => this.ManagementSaved?.Invoke(room));
        this.RoomActions = new RoomActionsViewModel(
            session,
            loc, time,
            this,
            () => this.CanManageActiveRoom,
            () => session.Account.IsOrganizationAdmin,
            room => this.RoomUpdated?.Invoke(room),
            () => this.ListInvalidated?.Invoke(),
            room => this.HistoryCleared?.Invoke(room),
            roomId => this.RoomLeft?.Invoke(roomId) ?? Task.CompletedTask);
        this.DetailsDrawer = new DetailsDrawerViewModel(
            loc,
            this,
            () => navigation.IsCompactLayout,
            () => this.IsDirectRoom,
            () => this.CanManageActiveRoom,
            () => navigation.IsDetailsPaneOpen = true,
            open => navigation.IsMobileDetailsOpen = open);
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
    }

    /// <summary>Raised when a change here shows in the conversation list.</summary>
    public event Action? ListInvalidated;

    /// <summary>Raised when the timeline of the given room must be rebuilt.</summary>
    public event Action<ConversationRoomItem>? TimelineInvalidated;

    /// <summary>Raised when an action of the details drawer changed the given room.</summary>
    public event Action<ConversationRoomItem>? RoomUpdated;

    /// <summary>Raised when a group-management switch was saved.</summary>
    public event Action<ConversationRoomItem>? ManagementSaved;

    /// <summary>Raised when the history of the given room was cleared.</summary>
    public event Action<ConversationRoomItem>? HistoryCleared;

    /// <summary>Raised when the member left or deleted the given room.</summary>
    public event Func<Guid, Task>? RoomLeft;

    /// <summary>Raised when the avatar of the active room arrived.</summary>
    public event Action<byte[]>? AvatarLoaded;

    /// <summary>Reply window of the open omnichannel conversation.</summary>
    public ReplyWindowViewModel ReplyWindow { get; }

    private ContactsViewModel Contacts { get; }

    private ServerAccountDescriptor Account => _session.Account;

    /// <summary>Shows the identity of <paramref name="room"/> in the header; the first part of opening it.</summary>
    internal void ShowIdentity(ConversationRoomItem room)
    {
        this.ActiveRoomId = room.RoomId;
        this.ActiveRoomTitle = room.Title;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
        this.ActiveRoomColorIndex = room.AvatarColorIndex;
        this.ActiveRoomIsOnline = room.IsOnline;
        this.IsOmnichannelRoom = room.Section == WorkspaceSection.Omnichannel;
        this.GroupParticipants.SetConversation(room.RoomId, room.Section == WorkspaceSection.Omnichannel && room.IsGroup);
    }

    /// <summary>Shows the markers, channel badge and send state of <paramref name="room"/>.</summary>
    internal void ShowSendState(ConversationRoomItem room)
    {
        this.RefreshActiveRoomMarkerState(room);
        this.ActiveRoomChannelBadge = ChannelPresentationTable.For(room.ExternalChannel).BadgeText;
        this.ShowsUnofficialChannelBadge = ChannelRiskPolicy.ShowsUnofficialBadge(room);
        this.IsOverseeReadOnly = room.IsOverseeReadOnly;
        this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
        this.ActiveRoomRefusesSend = !GroupConversationPolicy.AllowsSend(room);
        this.ReplyWindow.Show(room);
    }

    /// <summary>Shows the pinned banner and the subtitle of <paramref name="room"/>.</summary>
    internal void ShowPinnedAndSubtitle(ConversationRoomItem room)
    {
        this.HasPinnedBanner = !string.IsNullOrWhiteSpace(room.PinnedMessagePreview);
        this.PinnedBannerText = MessageBodyDisplay.Resolve(room.PinnedMessagePreview, room.ExternalChannel, _loc);
        this.PinnedBannerMessageId = room.PinnedMessageId ?? Guid.Empty;
        this.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);
    }

    /// <summary>Fills the details drawer switches, rights, members and quick labels from <paramref name="room"/>.</summary>
    internal void ShowDetails(ConversationRoomItem room, IReadOnlyList<ConversationMemberItem> members)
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
            ? _omnichannel().Permissions.CanHandle
            : !this.IsGroupOrChannel
                || callerIsAdmin
                || (room.MemberPermissions & RoomMemberPermissions.ChangeNameAndAvatar) != 0;

        this.RoomMembers.ShowCount(room.MemberCount, members.Count);
        this.Management.Load(room);
        this.RoomMembers.Rebuild(members, callerIsAdmin);
        this.RebuildQuickRoomLabelsFromManager(room);
    }

    /// <summary>Loads the board, the mutual groups and the avatar of <paramref name="room"/>.</summary>
    internal async Task LoadDetailsAsync(ConversationRoomItem room, CancellationToken ct)
    {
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

    private void RequestAvatar(Guid objectId, Action<byte[]> onReady)
        => _avatars.Request(objectId, onReady);

    private void ApplyActiveRoomAvatar(Guid roomId, byte[] bytes)
    {
        if (roomId != this.ActiveRoomId)
        {
            return;
        }

        this.ActiveRoomAvatarBytes = bytes;
        this.AvatarLoaded?.Invoke(bytes);
    }

    /// <summary>Opens the profile of a member of this server.</summary>
    internal async Task OpenMemberProfileAsync(Guid memberId)
    {
        if (_onOpenMemberProfile is not null && memberId != Guid.Empty)
        {
            await _onOpenMemberProfile(memberId).ConfigureAwait(true);
        }
    }

    /// <summary>Raises the mute state again and copies pin and hide onto the drawer switches.</summary>
    internal void NotifyMuteStateChanged()
    {
        this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));
        this.RoomActions.IsPinned = _cache.FindRoom(this.ActiveRoomId)?.IsPinned ?? this.RoomActions.IsPinned;
        this.RoomActions.IsHidden = _cache.FindRoom(this.ActiveRoomId)?.IsHidden ?? this.RoomActions.IsHidden;
    }

    /// <summary>Applies a pin and mute update pushed for the active omnichannel conversation.</summary>
    internal void ApplyMarkers(ConversationRoomItem room)
    {
        this.RefreshActiveRoomMarkerState(room);
        this.RoomActions.IsPinned = room.IsPinned;
        this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));
        this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
        this.ReplyWindow.Show(room);
    }

    /// <summary>Raises the marker right again after the permissions or the channel accounts changed.</summary>
    internal void NotifyMarkerRightsChanged() => this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));

    /// <summary>Raises the capture-protection state after the room or its sharing switch changed.</summary>
    internal void NotifySharingBlockedChanged() => this.OnPropertyChanged(nameof(this.IsActiveRoomSharingBlocked));

    /// <summary>Records that the server refused a message to a stranger.</summary>
    internal void MarkStrangerMessageBlocked()
    {
        _strangerMessageBlocked = true;
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
    }

    /// <summary>Raises the localized banner texts again.</summary>
    internal void NotifyLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
        this.OnPropertyChanged(nameof(this.OverseeBannerText));
        this.ReplyWindow.Refresh();
    }

    private void ApplyRoomMuteChanged(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        this.NotifyMuteStateChanged();
        this.ListInvalidated?.Invoke();
    }

    private void ApplyRoomProfileSaved(ConversationRoomItem updated, byte[]? avatarBytes)
    {
        _cache.UpdateRoom(updated);
        this.ActiveRoomTitle = updated.Title;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(updated.Title);
        this.ActiveRoomAvatarBytes = avatarBytes;
        this.ListInvalidated?.Invoke();
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceNavigationViewModel.IsCompactLayout):
                this.DetailsDrawer.NotifyLayoutChanged();
                this.GroupParticipants.NotifyDetailsOpenChanged();
                this.OnPropertyChanged(nameof(this.IsActiveRoomSharingBlocked));
                break;
            case nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen):
                this.OnPropertyChanged(nameof(this.IsActiveRoomSharingBlocked));
                break;
            case nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen):
            case nameof(WorkspaceNavigationViewModel.IsDetailsPaneOpen):
                this.GroupParticipants.NotifyDetailsOpenChanged();
                break;
            default:
                break;
        }
    }

    private bool _strangerMessageBlocked;

    /// <summary>Relationship state of the active 1-1 direct conversation peer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStrangerBanner))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerUnconnected))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerPendingIncoming))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerPendingOutgoing))]
    [NotifyPropertyChangedFor(nameof(StrangerBannerText))]
    public partial ContactRelationshipKind ActivePeerRelationship { get; set; } = ContactRelationshipKind.Friend;

    /// <summary>Pending friend request ID for the active 1-1 peer, if any.</summary>
    public Guid? ActivePeerPendingRequestId { get; private set; }

    /// <summary>True when the active room is an internal 1-1 direct chat with a non-friend colleague.</summary>
    public bool ShowStrangerBanner
        => this.HasSelectedRoom
           && this.IsDirectRoom
           && !this.IsOmnichannelRoom
           && this.ActivePeerRelationship != ContactRelationshipKind.Friend;

    /// <summary>True when the active stranger has no pending friend request.</summary>
    public bool IsActivePeerUnconnected => this.ActivePeerRelationship == ContactRelationshipKind.None;

    /// <summary>True when the active stranger sent us a pending friend request.</summary>
    public bool IsActivePeerPendingIncoming => this.ActivePeerRelationship == ContactRelationshipKind.PendingIncoming;

    /// <summary>True when we already sent a pending friend request to the active stranger.</summary>
    public bool IsActivePeerPendingOutgoing => this.ActivePeerRelationship == ContactRelationshipKind.PendingOutgoing;

    /// <summary>Localized banner message for the active 1-1 stranger conversation.</summary>
    public string StrangerBannerText
        => _strangerMessageBlocked
            ? _loc.StrangerMessageBlockedNotice
            : this.ActivePeerRelationship switch
            {
                ContactRelationshipKind.PendingIncoming => _loc.StrangerBannerIncomingRequest,
                ContactRelationshipKind.PendingOutgoing => _loc.StrangerBannerOutgoingRequest,
                ContactRelationshipKind.Friend or ContactRelationshipKind.None or _ => _loc.StrangerBannerNotInContacts,
            };

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendStrangerFriendRequestAsync(CancellationToken ct)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Kind != ConversationKind.Direct || room.PeerMemberId == Guid.Empty)
        {
            return;
        }

        string greeting = _loc.Format("ContactsDefaultGreetingFormat", this.Account.DisplayName);
        await this.SendFriendRequestToPeerAsync(room.PeerMemberId, greeting, "chat", ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AcceptStrangerRequestAsync(CancellationToken ct)
    {
        if (this.ActivePeerPendingRequestId is not { } requestId)
        {
            return;
        }

        OpStatus status = await _session.RespondFriendRequestAsync(requestId, true, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RejectStrangerRequestAsync(CancellationToken ct)
    {
        if (this.ActivePeerPendingRequestId is not { } requestId)
        {
            return;
        }

        OpStatus status = await _session.RespondFriendRequestAsync(requestId, false, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CancelStrangerRequestAsync(CancellationToken ct)
    {
        if (this.ActivePeerPendingRequestId is not { } requestId)
        {
            return;
        }

        OpStatus status = await _session.CancelFriendRequestAsync(requestId, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    internal async Task SendFriendRequestToPeerAsync(
        Guid targetMemberId,
        string? greeting,
        string source,
        CancellationToken ct = default)
    {
        string effectiveGreeting = string.IsNullOrWhiteSpace(greeting)
            ? _loc.Format("ContactsDefaultGreetingFormat", this.Account.DisplayName)
            : greeting.Trim();

        (OpStatus status, _, _) = await _session
            .SendFriendRequestAsync(targetMemberId, effectiveGreeting, source, ct)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    internal void RefreshActivePeerRelationship()
    {
        _strangerMessageBlocked = false;
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Kind != ConversationKind.Direct || room.Section != WorkspaceSection.InternalChat)
        {
            this.ActivePeerPendingRequestId = null;
            this.ActivePeerRelationship = ContactRelationshipKind.Friend;
            return;
        }

        (ContactRelationshipKind rel, Guid? reqId) = this.Contacts.GetRelationship(room.PeerMemberId);
        this.ActivePeerPendingRequestId = reqId;
        this.ActivePeerRelationship = rel;
        this.OnPropertyChanged(nameof(this.ShowStrangerBanner));
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
    }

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

    /// <summary>Formatted mutual group count label.</summary>
    [ObservableProperty]
    public partial string ActiveRoomMutualGroupsCountText { get; set; } = string.Empty;

    internal void RebuildQuickRoomLabelsFromManager(ConversationRoomItem room)
    {
        ConversationLabelManagerViewModel manager = room.Section == WorkspaceSection.Omnichannel
            ? _omnichannelLabels
            : _labels;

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
        if (isOmnichannel && !_omnichannel().Permissions.CanHandle)
        {
            _omnichannel().Fail(OpStatus.Forbidden, OmnichannelErrorKind.General);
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
            _omnichannel().ClearError();
            OpStatus status = await _session.SetOmnichannelRoomLabelsAsync(room.RoomId, assignedIds).ConfigureAwait(true);
            if (status == OpStatus.Ok)
            {
                IReadOnlyList<ConversationLabelItem> refreshed = await _session.LoadOmnichannelLabelsAsync().ConfigureAwait(true);
                _omnichannelLabels.ApplyLabels(refreshed);
            }
            else
            {
                RestoreAssignments(previous);
                _omnichannel().Fail(status, OmnichannelErrorKind.Tag);
            }
        }
        else
        {
            OpStatus status = ComposerLimits.SelectionFits(assignedIds.Count, ComposerLimits.MaxLabelsPerRoom) ? await _session.SetRoomLabelsAsync(room.RoomId, assignedIds).ConfigureAwait(true) : OpStatus.Invalid;
            if (status == OpStatus.Ok)
            {
                IReadOnlyList<ConversationLabelItem> refreshed = await _session.LoadLabelsAsync().ConfigureAwait(true);
                _labels.ApplyLabels(refreshed);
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

    private bool _activeRoomOffersMarkers;

    /// <summary>True when the platform of the active room supports pin, mute and manual-unread markers.</summary>
    public bool ActiveRoomOffersMarkers
    {
        get => _activeRoomOffersMarkers;
        private set
        {
            if (_activeRoomOffersMarkers != value)
            {
                _activeRoomOffersMarkers = value;
                this.OnPropertyChanged();
            }
        }
    }

    /// <summary>True when the member may set markers on the active room (assign right, or read right as the account manager).</summary>
    public bool CanSetActiveRoomMarkers
        => _cache.FindRoom(this.ActiveRoomId) is { } room
            && ThreadMarkerPolicy.Allows(room, _omnichannel().Permissions, _session.IsChannelAccountManager(room.ChannelAccountId));

    private void RefreshActiveRoomMarkerState(ConversationRoomItem? room)
    {
        this.ActiveRoomOffersMarkers = room is not null && ThreadMarkerPolicy.Offers(room);
        this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));
    }

    /// <summary>Add Members modal controller for the active group or channel.</summary>
    public AddRoomMembersModalViewModel AddMembersModal { get; }

    /// <summary>Mute Conversation duration modal and the unmute shortcut of the active room.</summary>
    public MuteConversationModalViewModel MuteModal { get; }

    /// <summary>Edit Group Profile modal (name, topic, avatar) of the active group or channel.</summary>
    public EditRoomProfileModalViewModel EditRoomProfileModal { get; }

    /// <summary>Read-only participants of the active group conversation, loaded in memory while the details are open.</summary>
    public GroupParticipantsViewModel GroupParticipants { get; }

    /// <summary>Group and 1-1 board of the active room: notes and reminders.</summary>
    public RoomBoardViewModel Board { get; }

    /// <summary>Typing indicator and "seen by" state of the active room.</summary>
    public RoomPresenceViewModel Presence { get; }

    /// <summary>Group-management switches of the details drawer.</summary>
    public RoomManagementViewModel Management { get; }

    /// <summary>Pin, hide, disappearing-messages, clear-history, leave and delete actions of the details drawer.</summary>
    public RoomActionsViewModel RoomActions { get; }

    /// <summary>Members sub-pane of the details drawer.</summary>
    public RoomMembersViewModel RoomMembers { get; }

    /// <summary>Sub-pane navigation, header title and overview-card expanders of the details drawer.</summary>
    public DetailsDrawerViewModel DetailsDrawer { get; }

    /// <summary>Active room identifier.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRoom))]
    [NotifyPropertyChangedFor(nameof(IsActiveRoomSharingBlocked))]
    public partial Guid ActiveRoomId { get; set; }

    /// <inheritdoc />
    ConversationRoomItem? IActiveRoomContext.ActiveRoom => _cache.FindRoom(this.ActiveRoomId);

    /// <summary>
    /// True while an internal room with "block sharing" is on screen: capture protection must be active and
    /// forward / copy / save are refused. False for omnichannel rooms and, on compact layouts, while only the conversation list shows.
    /// </summary>
    public bool IsActiveRoomSharingBlocked
        => !this.IsOmnichannelRoom
           && (!_navigation.IsCompactLayout || _navigation.IsMobileConversationOpen)
           && this.IsRoomSharingBlocked(this.ActiveRoomId);

    /// <summary>How strongly the host platform can block capture; installed by the shell after the platform head set its service.</summary>
    public ContentProtectionLevel ContentProtection
    {
        get => _contentProtection;
        set
        {
            if (_contentProtection == value)
            {
                return;
            }

            _contentProtection = value;
            this.OnPropertyChanged(nameof(this.ContentProtection));
            this.OnPropertyChanged(nameof(this.SharingBlockedBannerText));
        }
    }

    /// <summary>Banner shown above a protected room; adds the honest limitation sentence unless capture is fully blocked.</summary>
    public string SharingBlockedBannerText
        => this.ContentProtection == ContentProtectionLevel.Enforced
            ? _loc.SharingBlockedBanner
            : _loc.SharingBlockedBanner + " " + _loc.SharingBlockedBannerPartial;

    private ContentProtectionLevel _contentProtection;

    /// <summary>True when <paramref name="roomId"/> is an internal room with "block sharing" on.</summary>
    internal bool IsRoomSharingBlocked(Guid roomId)
        => _cache.FindRoom(roomId) is { Section: not WorkspaceSection.Omnichannel, IsSharingBlocked: true };

    /// <summary>Active room title in the chat header.</summary>
    [ObservableProperty]
    public partial string ActiveRoomTitle { get; set; } = string.Empty;

    /// <summary>Active room subtitle (online state, member count, or channel description).</summary>
    [ObservableProperty]
    public partial string ActiveRoomSubtitle { get; set; } = string.Empty;

    /// <summary>Avatar initials for the active room header.</summary>
    [ObservableProperty]
    public partial string ActiveRoomInitials { get; set; } = "NX";

    /// <summary>Avatar palette index for the active room header.</summary>
    [ObservableProperty]
    public partial int ActiveRoomColorIndex { get; set; }

    /// <summary>Whether the active room peer is online.</summary>
    [ObservableProperty]
    public partial bool ActiveRoomIsOnline { get; set; }

    /// <summary>True when the active room is an omnichannel customer conversation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirectRoom))]
    [NotifyPropertyChangedFor(nameof(IsActiveRoomSharingBlocked))]
    public partial bool IsOmnichannelRoom { get; set; }

    partial void OnIsOmnichannelRoomChanged(bool value)
    {
        _ = value;
        this.DetailsDrawer.NotifyRoomKindChanged();
    }

    /// <summary>True when replies to the customer of the active omnichannel conversation cannot be sent right now.</summary>
    [ObservableProperty]
    public partial bool IsExternalSendUnavailable { get; set; }

    /// <summary>True when the policy does not allow sending to the active room: a group on a channel without the groups capability; set on room select.</summary>
    [ObservableProperty]
    public partial bool ActiveRoomRefusesSend { get; set; }

    /// <summary>Channel badge code (<c>Z</c> or <c>M</c>) for the active omnichannel conversation.</summary>
    [ObservableProperty]
    public partial string ActiveRoomChannelBadge { get; set; } = string.Empty;

    /// <summary>True when the active room's platform is connected without an official interface; the header badge cannot be dismissed.</summary>
    [ObservableProperty]
    public partial bool ShowsUnofficialChannelBadge { get; set; }

    /// <summary>True when the active room is in audited read-only Oversee mode.</summary>
    [ObservableProperty]
    public partial bool IsOverseeReadOnly { get; set; }

    /// <summary>True when the active room has a pinned message banner.</summary>
    [ObservableProperty]
    public partial bool HasPinnedBanner { get; set; }

    /// <summary>Preview text in the pinned message banner.</summary>
    [ObservableProperty]
    public partial string PinnedBannerText { get; set; } = string.Empty;

    /// <summary>Target message ID of the pinned banner.</summary>
    [ObservableProperty]
    public partial Guid PinnedBannerMessageId { get; set; }

    /// <summary>True when a room is selected.</summary>
    public bool HasSelectedRoom => this.ActiveRoomId != Guid.Empty;

    /// <summary>Localized audited Oversee banner text.</summary>
    public string OverseeBannerText => _loc.Get("OverseeBannerText");
}

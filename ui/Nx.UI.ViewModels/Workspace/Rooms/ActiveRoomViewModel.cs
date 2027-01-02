// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Nx.UI.ViewModels.Workspace.Omnichannel.Groups;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Rooms.Board;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// The open room: header, kind, rights, sharing block, pinned banner and mutual groups, with the child ViewModels
/// that act on that room, the peer relationship and the quick labels among them.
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
        this.ReplyWindow = new ReplyWindowViewModel(dispatcher, loc, time);
        this.MessagesLoading = new LoadingPlaceholder(time, dispatcher.Post);

        this.RoomMembers = new RoomMembersViewModel(
            session,
            loc,
            this,
            () => session.Account.MemberId,
            () => this.CanManageActiveRoom,
            this.OpenMemberProfileAsync,
            id => avatars.TryGet(id, out byte[]? bytes) ? bytes : null,
            avatars.Request,
            cache.SetActiveMembers);
        this.AddMembersDialog = new AddRoomMembersDialogViewModel(
            session,
            loc,
            () => this.MayAddMembers(cache.FindRoom(this.ActiveRoomId)),
            () => this.ActiveRoomId,
            cache.FindRoom,
            () => session.Account.MemberId,
            () => cache.ActiveMembers,
            ct => this.RoomMembers.ReloadAndCountAsync(ct),
            time,
            this.MayAddMembers);
        this.MuteDialog = new MuteConversationDialogViewModel(session, loc, time, this, cache.FindRoom, this.ApplyRoomMuteChanged);
        this.EditRoomProfileDialog = new EditRoomProfileDialogViewModel(
            session.RoomManagement,
            loc,
            cache.FindRoom,
            filePicker.PickImageAsync,
            this.ApplyRoomProfileSaved,
            session.ChannelTools.UploadMediaAsync,
            this.SaveChannelGroupProfileAsync);
        this.GroupParticipants = new GroupParticipantsViewModel(session.GroupParticipantClient, loc, () => navigation.IsCompactLayout ? navigation.IsMobileDetailsOpen : navigation.IsDetailsPaneOpen, time);
        this.ChannelGroup = new ChannelGroupViewModel(
            session.ChannelTools,
            loc,
            time,
            () => navigation.IsCompactLayout ? navigation.IsMobileDetailsOpen : navigation.IsDetailsPaneOpen,
            () => _omnichannel().Permissions.CanHandle,
            null,
            (room, existing) => this.AddChannelMembersRequested?.Invoke(room, existing),
            () => [.. this.GroupParticipants.Items.Select(static p => new ChannelGroupMemberItemViewModel(
                string.Empty,
                p.DisplayName,
                string.Empty,
                false,
                false,
                false,
                false,
                false,
                new CommunityToolkit.Mvvm.Input.RelayCommand(static () => { }),
                new CommunityToolkit.Mvvm.Input.RelayCommand(static () => { }),
                new CommunityToolkit.Mvvm.Input.RelayCommand(static () => { }),
                new CommunityToolkit.Mvvm.Input.RelayCommand(static () => { }),
                new CommunityToolkit.Mvvm.Input.RelayCommand(static () => { })))]);
        this.GroupParticipants.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GroupParticipantsViewModel.HasItems))
            {
                this.ChannelGroup.ApplyOfflineFallback(this.GroupParticipants.Items);
            }
            else if (args.PropertyName == nameof(GroupParticipantsViewModel.IsVisible))
            {
                this.OnPropertyChanged(nameof(this.ShowLegacyGroupParticipants));
            }
        };
        this.ChannelGroup.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChannelGroupViewModel.IsSupported))
            {
                this.OnPropertyChanged(nameof(this.ShowLegacyGroupParticipants));
            }
        };
        this.Board = new RoomBoardViewModel(session.RoomBoard, loc, time, this);
        this.Presence = new RoomPresenceViewModel(session.Presence, this, () => cache.ActiveMembers, session.Account.MemberId, () => preferences.Current.SendTypingIndicator, dispatcher, time, loc, room => this.TimelineInvalidated?.Invoke(room));
        this.Management = new RoomManagementViewModel(
            session.RoomManagement,
            this,
            cache.FindRoom,
            () => this.CanChangeRoomSettings,
            room => this.ManagementSaved?.Invoke(room),
            loc);
        this.RoomActions = new RoomActionsViewModel(
            session,
            loc, time,
            this,
            cache.FindRoom,
            () => this.CanChangeRoomSettings,
            () => session.Account.IsOrganizationAdmin,
            () => cache.ActiveMembers.Any(m => m.Role == RoomMemberRole.Owner && m.MemberId != session.Account.MemberId),
            room => this.RoomUpdated?.Invoke(room),
            () => this.ListInvalidated?.Invoke(),
            room => this.HistoryCleared?.Invoke(room),
            roomId => this.RoomLeft?.Invoke(roomId) ?? Task.CompletedTask);
        this.DetailsDrawer = new DetailsDrawerViewModel(
            loc,
            this,
            () => navigation.IsCompactLayout,
            () => this.IsDirectRoom,
            () => this.CanManageActiveRoom || this.ChannelGroup.IsSupported,
            () => this.IsOverseeReadOnly,
            () => navigation.IsDetailsPaneOpen = true,
            open => navigation.IsMobileDetailsOpen = open);
        this.DetailsDrawer.BoardOpened += () =>
        {
            if (this.IsOmnichannelRoom)
            {
                _ = this.ChannelGroup.EnsureBoardLoadedAsync();
            }
            else
            {
                _ = this.Board.ReloadStoredAsync(this.ActiveRoomId);
            }
        };
        this.DetailsDrawer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DetailsDrawerViewModel.SubPane) && this.IsOmnichannelRoom)
            {
                switch (this.DetailsDrawer.SubPane)
                {
                    case DetailsSubPane.Members:
                        _ = this.ChannelGroup.EnsureMembersLoadedAsync();
                        break;
                    case DetailsSubPane.ManageGroup:
                        _ = this.ChannelGroup.EnsureManageLoadedAsync();
                        break;
                    case DetailsSubPane.Board:
                        _ = this.ChannelGroup.EnsureBoardLoadedAsync();
                        break;
                    case DetailsSubPane.Overview:
                    case DetailsSubPane.PhotosVideos:
                    case DetailsSubPane.Files:
                    case DetailsSubPane.Links:
                    case DetailsSubPane.MutualGroups:
                    case DetailsSubPane.SearchInChat:
                    default:
                        break;
                }
            }
        };
        this.Relationship = new RoomPeerRelationshipViewModel(
            session,
            loc,
            () => cache.FindRoom(this.ActiveRoomId),
            () => this.HasSelectedRoom && this.IsDirectRoom,
            contacts.GetRelationship,
            contacts.RefreshAsync);
        this.QuickLabels = new RoomQuickLabelsViewModel(
            session,
            loc,
            () => cache.FindRoom(this.ActiveRoomId),
            labels,
            omnichannelLabels,
            () => omnichannel().Permissions.CanHandle,
            roomId => omnichannel().ClearError(OmnichannelAction.Tag, roomId),
            roomId => omnichannel().Fail(OmnichannelAction.Tag, roomId, OpStatus.Forbidden),
            (roomId, status) => omnichannel().Fail(OmnichannelAction.Tag, roomId, status));
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;

        // The workspace disposes its session with itself, so nothing is left to take these off.
        session.OrganizationAdminChanged += _ => dispatcher.Post(this.FollowCallerRights);
        session.OrganizationProfile.OrganizationProfileChanged += () => dispatcher.Post(this.FollowCallerRights);
    }

    /// <summary>Raised when a change here shows in the conversation list.</summary>
    public event Action? ListInvalidated;

    /// <summary>Raised when the timeline of the given room must be rebuilt.</summary>
    public event Action<ConversationRoomItem>? TimelineInvalidated;

    /// <summary>Raised before a change to the open room takes away the member's right to post in it.</summary>
    public event Action? PostingRightLost;

    /// <summary>Raised whenever a room in which the member may not post is opened or redrawn, with its identifier.</summary>
    public event Action<Guid>? RestrictedRoomShown;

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

    /// <summary>Raised when the user asks to add friends into the active channel group.</summary>
    internal event Action<ConversationRoomItem, IReadOnlyCollection<string>>? AddChannelMembersRequested;

    /// <summary>The blocks that stand for the messages of a conversation of which nothing is stored.</summary>
    public LoadingPlaceholder MessagesLoading { get; }

    /// <summary>Reply window of the open omnichannel conversation.</summary>
    public ReplyWindowViewModel ReplyWindow { get; }

    /// <summary>The clock of the room, for what waits before it reads again.</summary>
    internal TimeProvider Time => _time;

    /// <summary>The open conversation as the cache holds it now.</summary>
    internal ConversationRoomItem? CurrentRoom => _cache.FindRoom(this.ActiveRoomId);

    /// <summary>
    /// Where the random part of the wait before the members are read again comes from, a value in [0, 1]. It keeps the
    /// apps that have one room open from reading it at the same moment.
    /// </summary>
    public Func<double> ReloadJitter { get; set; } = Random.Shared.NextDouble;

    /// <summary>Shows the identity of <paramref name="room"/> in the header; the first part of opening it.</summary>
    internal void ShowIdentity(ConversationRoomItem room)
    {
        this.ActiveRoomId = room.RoomId;
        this.ShowTitle(room);
        this.ActiveRoomColorIndex = room.AvatarColorIndex;
        this.IsOmnichannelRoom = room.Section == WorkspaceSection.Omnichannel;
        this.GroupParticipants.SetConversation(room.RoomId, room.Section == WorkspaceSection.Omnichannel && room.IsGroup);
        this.ChannelGroup.SetRoom(room);
        this.FollowRowIdentity();
    }

    /// <summary>The picture loader of the workspace.</summary>
    internal AvatarBytesHydrator Avatars => _avatars;

    // What the rows of a customer conversation were last built with. The card of a friend request also shows who may
    // answer and whether the account can.
    private (Guid RoomId, string Title, Guid AvatarObjectId, string Assignees, bool Unavailable) _rowIdentity;

    partial void OnActiveRoomTitleChanged(string value)
    {
        this.OnPropertyChanged(nameof(this.SpokenTitle));
        this.FollowRowIdentity();
    }

    // The rows of a customer conversation carry its name and picture, so a change of either builds them again.
    private void FollowRowIdentity()
    {
        if (_cache.FindRoom(this.ActiveRoomId) is not { Section: WorkspaceSection.Omnichannel } room)
        {
            return;
        }

        (Guid RoomId, string Title, Guid AvatarObjectId, string Assignees, bool Unavailable) now = (room.RoomId, room.Title, room.AvatarObjectId, string.Join(',', room.AssigneeMemberIds), room.IsExternalSendUnavailable);
        if (now == _rowIdentity)
        {
            return;
        }

        bool isSameRoom = now.RoomId == _rowIdentity.RoomId;
        _rowIdentity = now;
        if (isSameRoom)
        {
            this.TimelineInvalidated?.Invoke(room);
        }
    }

    /// <summary>Whether the customer of the open conversation is not a friend of the channel account.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenTitle))]
    public partial bool IsActiveCustomerStranger { get; set; }

    /// <summary>The title as a screen reader says it, with the mark when there is one.</summary>
    public string SpokenTitle => this.IsActiveCustomerStranger
        ? string.Format(_loc.ActiveCulture, _loc.CustomerStrangerNameFormat, this.ActiveRoomTitle)
        : this.ActiveRoomTitle;

    /// <summary>Shows the title of <paramref name="room"/> and the initials made from it.</summary>
    internal void ShowTitle(ConversationRoomItem room)
    {
        this.ActiveRoomTitle = room.Title;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
        this.IsActiveCustomerStranger = room.IsCustomerStranger;
    }

    /// <summary>Shows the markers, channel badge and send state of <paramref name="room"/>.</summary>
    internal void ShowSendState(ConversationRoomItem room)
    {
        this.RefreshActiveRoomMarkerState(room);
        this.ActiveRoomChannelBadge = ChannelPresentationTable.For(room.ExternalChannel).BadgeText;
        this.ShowsUnofficialChannelBadge = ChannelRiskPolicy.ShowsUnofficialBadge(room);
        this.IsOverseeReadOnly = room.IsOverseeReadOnly;
        this.IsOverseenRoomDeleted = room.IsDeleted;
        if (IsRestricted(room))
        {
            // Before the composer goes, and also from one restricted room to another, where nothing else changes.
            this.RestrictedRoomShown?.Invoke(room.RoomId);
        }

        // Before the restriction, so that the line in the composer's place is read once, with the right text.
        this.IsRoomClosed = room.IsClosed;
        this.IsPostingRestricted = IsRestricted(room);
        this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
        this.ActiveRoomRefusesSend = !GroupConversationPolicy.AllowsSend(room);
        this.ReplyWindow.Show(room);
        this.RoomActions.RefreshDangerRights();
    }

    // Oversee has its own read-only banner.
    private static bool IsRestricted(ConversationRoomItem room) => !room.IsOverseeReadOnly && !RoomPostingRule.MayPost(room);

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
        this.RoomActions.IsPinned = room.IsPinned;
        this.RaiseMuteState();
        this.RoomActions.IsHidden = room.IsHidden;
        this.RoomActions.DisappearingSeconds = room.DisappearingSeconds;
        this.RoomActions.SharingBlocked.IsBlocked = room.IsSharingBlocked;
        this.RoomActions.NotifyLevel.Refresh();

        _ = this.ShowRights(room);

        this.RoomMembers.ShowCount(room.MemberCount, members.Count);
        this.Management.Load(room);
        this.RoomMembers.ShowRows(room.RoomId, members, this.CanManageActiveRoom);
        this.QuickLabels.Rebuild(room);
    }

    private const string ManageMembersPermission = "chat.room.manage_members";

    // The room CanAddMembers was last computed for.
    private Guid _addRightRoomId;

    /// <summary>
    /// The client's copy of the server's <c>RoomAuthorizer.CanAddMembers</c>, with closed and oversee: a room owner or
    /// moderator who holds the permission, or an organization admin in a public channel; never in a unit's group.
    /// </summary>
    /// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
    public bool MayAddMembers(ConversationRoomItem? room)
        => room is
        {
            Kind: ConversationKind.PublicChannel or ConversationKind.PrivateChannel,
            ManagedUnitKind: OrganizationUnitKind.None,
            IsClosed: false,
            IsOverseeReadOnly: false,
        }
            && ((room.MyRole is RoomMemberRole.Owner or RoomMemberRole.Moderator
                    && _session.Account.EffectivePermissions.Contains(ManageMembersPermission))
                || (room.Kind == ConversationKind.PublicChannel && _session.Account.IsOrganizationAdmin));

    // True when the answer changed for the room that was already shown.
    private bool ShowAddRight(ConversationRoomItem room)
    {
        bool may = this.MayAddMembers(room);
        bool changed = _addRightRoomId == room.RoomId && may != this.CanAddMembers;
        _addRightRoomId = room.RoomId;
        this.CanAddMembers = may;
        if (!may && this.AddMembersDialog.IsOpen)
        {
            this.AddMembersDialog.CloseCommand.Execute(null);
        }

        return changed;
    }

    // The caller's permissions or organization role changed, with no change of the room.
    private void FollowCallerRights()
    {
        if (_cache.FindRoom(this.ActiveRoomId) is { } room
            && this.ShowAddRight(room)
            && _cache.TryGetRoomMessages(room.RoomId, out _))
        {
            this.TimelineInvalidated?.Invoke(room);
        }
    }

    /// <summary>
    /// Takes the rights of a room as it is opened, before its members load: until then the screen would offer what the
    /// room left before allowed.
    /// </summary>
    internal void ShowOpenedRoomRights(ConversationRoomItem room) => _ = this.ShowRights(room);

    // What the member may do in the room follows their role in it, on opening and on every change.
    private bool ShowRights(ConversationRoomItem room)
    {
        this.IsGroupOrChannel = room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel;
        this.IsManagedRoom = this.IsGroupOrChannel && room.ManagedUnitKind != OrganizationUnitKind.None;
        this.CanManageActiveRoom = this.IsGroupOrChannel && room.MyRole is RoomMemberRole.Owner or RoomMemberRole.Moderator;
        this.RoomActions.SharingBlocked.Refresh();
        this.CanEditActiveRoomInfo = room.Section == WorkspaceSection.Omnichannel
            ? _omnichannel().Permissions.CanHandle
            : !this.IsGroupOrChannel
                || (!room.IsClosed
                    && (this.CanManageActiveRoom || (room.MemberPermissions & RoomMemberPermissions.ChangeNameAndAvatar) != 0));
        return this.ShowAddRight(room);
    }

    /// <summary>Removes the "not saved" notices when another room, or this one again, is opened.</summary>
    internal void ForgetSaveFailures()
    {
        this.RoomActions.ForgetSaveFailures();
        this.RoomMembers.Notice.Clear();
        this.AddMembersDialog.Notice.Clear();
        this.Board.Notice.Clear();
        this.QuickLabels.Notice.Clear();
        this.MuteDialog.SaveFailed = false;
        this.Management.SaveFailed = false;
    }

    /// <summary>Forgets the open room: nothing of it stays in the header or the drawer.</summary>
    internal void Clear()
    {
        this.ForgetSaveFailures();
        this.ActiveRoomId = Guid.Empty;
        this.MessagesLoading.Stop();
        this.ActiveRoomTitle = string.Empty;
        this.IsActiveCustomerStranger = false;
        this.ActiveRoomSubtitle = string.Empty;
        this.ActiveRoomInitials = string.Empty;
        this.ActiveRoomColorIndex = 0;
        this.ActiveRoomAvatarBytes = null;
        this.IsOmnichannelRoom = false;
        this.ActiveRoomChannelBadge = string.Empty;
        this.ShowsUnofficialChannelBadge = false;
        this.IsExternalSendUnavailable = false;
        this.ActiveRoomRefusesSend = false;
        this.ReplyWindow.Clear();
        this.QuickLabels.Items.Clear();
        this.Board.Items.Clear();
        this.IsGroupOrChannel = false;
        this.IsOverseeReadOnly = false;
        this.IsOverseenRoomDeleted = false;
        this.IsRoomClosed = false;
        this.IsPostingRestricted = false;
        this.CanManageActiveRoom = false;
        this.CanEditActiveRoomInfo = false;
        this.IsManagedRoom = false;
        this.CanAddMembers = false;
        _addRightRoomId = Guid.Empty;
        this.AddMembersDialog.CloseCommand.Execute(null);
        this.HasPinnedBanner = false;
        this.PinnedBannerText = string.Empty;
        this.PinnedBannerMessageId = Guid.Empty;
        this.MutualGroups.Clear();
        this.ActiveRoomMutualGroupsCountText = string.Empty;
        this.DetailsDrawer.SubPane = DetailsSubPane.Overview;
        this.RoomMembers.ShowCount(0, 0);
        this.RoomMembers.Rebuild([], false);
        this.GroupParticipants.SetConversation(Guid.Empty, false);
        this.ChannelGroup.SetRoom(null);
        this.Relationship.Refresh();
        this.NotifySharingBlockedChanged();
    }

    /// <summary>Redraws what a push changed about the open room, keeping the drawer page the member is on.</summary>
    internal void ShowRoomChange(ConversationRoomItem before, ConversationRoomItem room)
    {
        this.ShowIdentity(room);
        bool wasRestricted = this.IsPostingRestricted;
        if (!wasRestricted && IsRestricted(room))
        {
            // While the input is still on screen, so that what is being typed can be taken into it.
            this.PostingRightLost?.Invoke();
        }

        this.ShowSendState(room);
        this.ShowPinnedAndSubtitle(room);
        this.RoomActions.DisappearingSeconds = room.DisappearingSeconds;
        bool addRightChanged = this.ShowRights(room);
        this.EditRoomProfileDialog.Follow(room);

        // The list on screen may be older than the new count, so it does not count here.
        if (before.MemberCount != room.MemberCount)
        {
            this.RoomMembers.ShowCount(room.MemberCount, 0);
        }

        bool roleChanged = before.MyRole != room.MyRole;
        if (roleChanged || before.ManagedUnitKind != room.ManagedUnitKind)
        {
            this.RoomMembers.Rebuild(_cache.ActiveMembers, this.CanManageActiveRoom);
        }

        this.Management.Load(room);

        // Which rows offer editing follows the right to post, and which offer removing follows the role.
        if ((roleChanged || addRightChanged || wasRestricted != this.IsPostingRestricted) && _cache.TryGetRoomMessages(room.RoomId, out _))
        {
            this.TimelineInvalidated?.Invoke(room);
        }

        if (before.AvatarObjectId != room.AvatarObjectId)
        {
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
    }

    /// <summary>Loads the board, the mutual groups and the avatar of <paramref name="room"/>.</summary>
    internal async Task LoadDetailsAsync(ConversationRoomItem room, CancellationToken ct)
    {
        await this.Board.ReloadAsync(room.RoomId, ct).ConfigureAwait(true);

        if (!this.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            IReadOnlyList<ConversationRoomItem> mutual = await _session.RoomManagement.LoadMutualGroupsAsync(room.PeerMemberId, ct).ConfigureAwait(true);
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

    private void RaiseMuteState()
    {
        this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));
        this.OnPropertyChanged(nameof(this.ActiveRoomMuteText));
    }

    /// <summary>Raises the mute state again and copies pin and hide onto the drawer switches.</summary>
    internal void NotifyMuteStateChanged()
    {
        this.RaiseMuteState();
        this.RoomActions.IsPinned = _cache.FindRoom(this.ActiveRoomId)?.IsPinned ?? this.RoomActions.IsPinned;
        this.RoomActions.IsHidden = _cache.FindRoom(this.ActiveRoomId)?.IsHidden ?? this.RoomActions.IsHidden;
    }

    /// <summary>Applies a pin and mute update pushed for the active omnichannel conversation.</summary>
    internal void ApplyMarkers(ConversationRoomItem room)
    {
        this.RefreshActiveRoomMarkerState(room);
        this.RoomActions.IsPinned = room.IsPinned;
        this.RaiseMuteState();
        this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
        this.ReplyWindow.Show(room);
        this.IsActiveCustomerStranger = room.IsCustomerStranger;
        this.FollowRowIdentity();
    }

    /// <summary>Raises the marker right again after the permissions or the channel accounts changed.</summary>
    internal void NotifyMarkerRightsChanged() => this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));

    /// <summary>Raises the capture-protection state after the room or its sharing switch changed.</summary>
    internal void NotifySharingBlockedChanged() => this.OnPropertyChanged(nameof(this.IsActiveRoomSharingBlocked));

    /// <summary>Records that the server refused a message to a stranger.</summary>
    internal void MarkStrangerMessageBlocked() => this.Relationship.MarkMessageBlocked();

    /// <summary>Raises the localized banner texts again.</summary>
    internal void NotifyLocaleChanged()
    {
        this.Relationship.NotifyLocaleChanged();
        this.OnPropertyChanged(nameof(this.ActiveRoomMuteText));
        this.OnPropertyChanged(nameof(this.OverseeBannerText));
        this.ReplyWindow.Refresh();
        this.RoomMembers.Rebuild(_cache.ActiveMembers, this.CanManageActiveRoom);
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

        // The dialog may belong to a room that is no longer on screen.
        if (updated.RoomId == this.ActiveRoomId)
        {
            this.ShowTitle(updated);
            this.ActiveRoomAvatarBytes = avatarBytes ?? this.ActiveRoomAvatarBytes;
        }

        this.ListInvalidated?.Invoke();
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceNavigationViewModel.IsCompactLayout):
                this.DetailsDrawer.NotifyLayoutChanged();
                this.GroupParticipants.NotifyDetailsOpenChanged();
                this.ChannelGroup.NotifyDetailsOpenChanged();
                this.OnPropertyChanged(nameof(this.IsActiveRoomSharingBlocked));
                break;
            case nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen):
                this.OnPropertyChanged(nameof(this.IsActiveRoomSharingBlocked));
                break;
            case nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen):
            case nameof(WorkspaceNavigationViewModel.IsDetailsPaneOpen):
                this.GroupParticipants.NotifyDetailsOpenChanged();
                this.ChannelGroup.NotifyDetailsOpenChanged();
                break;
            default:
                break;
        }
    }

    /// <summary>Mutual groups shared with the peer of the active 1-1 direct chat.</summary>
    public ObservableRangeList<ConversationRoomItem> MutualGroups { get; } = [];

    /// <summary>True when the active room is a group/channel (not a 1-1 direct chat).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirectRoom))]
    public partial bool IsGroupOrChannel { get; set; }

    partial void OnIsGroupOrChannelChanged(bool value)
    {
        _ = value;
        this.DetailsDrawer.NotifyRoomKindChanged();
        this.Relationship.NotifyRoomKindChanged();
    }

    /// <summary>True when the active room is a 1-1 direct chat.</summary>
    public bool IsDirectRoom => !this.IsGroupOrChannel && !this.IsOmnichannelRoom;

    /// <summary>True when the caller is Owner or Admin of the active room.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeRoomSettings))]
    public partial bool CanManageActiveRoom { get; set; }

    /// <summary>True when the caller may add members to the open room; every way to the dialog follows it.</summary>
    [ObservableProperty]
    public partial bool CanAddMembers { get; set; }

    /// <summary>True in a group that follows an organization unit: its members and name come from the admin portal.</summary>
    [ObservableProperty]
    public partial bool IsManagedRoom { get; set; }

    /// <summary>True when the caller may change the room's settings or delete it: a closed room is reopened first.</summary>
    public bool CanChangeRoomSettings => this.CanManageActiveRoom && !this.IsRoomClosed;

    /// <summary>True when the caller may edit the group's name/avatar or open the peer's profile.</summary>
    [ObservableProperty]
    public partial bool CanEditActiveRoomInfo { get; set; }

    /// <summary>Decoded S3 avatar bytes for the active room or peer.</summary>
    [ObservableProperty]
    public partial byte[]? ActiveRoomAvatarBytes { get; set; }

    /// <summary>True when notifications are muted for the active room.</summary>
    public bool IsActiveRoomMuted => _cache.FindRoom(this.ActiveRoomId) is { } room && RoomMuteState.IsActive(room, _time.GetUtcNow());

    /// <summary>Says until when the active room is muted; empty when it is not.</summary>
    public string ActiveRoomMuteText => _cache.FindRoom(this.ActiveRoomId) is { } room
        ? RoomMuteState.Describe(room, _time.GetUtcNow(), _time.LocalTimeZone, _loc)
        : string.Empty;

    /// <summary>Formatted mutual group count label.</summary>
    [ObservableProperty]
    public partial string ActiveRoomMutualGroupsCountText { get; set; } = string.Empty;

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
            && ThreadMarkerPolicy.Allows(room, _omnichannel().Permissions, _session.ChannelAccounts.IsChannelAccountManager(room.ChannelAccountId));

    private void RefreshActiveRoomMarkerState(ConversationRoomItem? room)
    {
        this.ActiveRoomOffersMarkers = room is not null && ThreadMarkerPolicy.Offers(room);
        this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));
    }

    /// <summary>Friend request state and stranger banner of the 1-1 peer of the active room.</summary>
    public RoomPeerRelationshipViewModel Relationship { get; }

    /// <summary>Quick-assign conversation label toggles of the active room.</summary>
    public RoomQuickLabelsViewModel QuickLabels { get; }

    /// <summary>Add Members dialog controller for the active group or channel.</summary>
    public AddRoomMembersDialogViewModel AddMembersDialog { get; }

    /// <summary>Mute Conversation duration dialog and the unmute shortcut of the active room.</summary>
    public MuteConversationDialogViewModel MuteDialog { get; }

    /// <summary>Edit Group Profile dialog (name, topic, avatar) of the active group or channel.</summary>
    public EditRoomProfileDialogViewModel EditRoomProfileDialog { get; }

    /// <summary>Read-only participants of the active group conversation, loaded in memory while the details are open.</summary>
    public GroupParticipantsViewModel GroupParticipants { get; }

    /// <summary>Live channel group roster, settings, invite link, and board controller.</summary>
    public ChannelGroupViewModel ChannelGroup { get; }

    /// <summary>True when the legacy message-sender participant card should be shown (no native group API).</summary>
    public bool ShowLegacyGroupParticipants => this.GroupParticipants.IsVisible && !this.ChannelGroup.IsSupported;

    private async Task<OpStatus> SaveChannelGroupProfileAsync(
        ConversationRoomItem room,
        string name,
        Guid avatarObjectId,
        bool pickedAvatar,
        CancellationToken ct)
    {
        if (!string.Equals(name, room.Title, StringComparison.Ordinal))
        {
            ChannelToolResult nameResult = await _session.ChannelTools.RunOperationAsync(
                new ChannelToolExecutionRequest(
                    room.RoomId,
                    Guid.Empty,
                    Guid.Empty,
                    ChannelWorkspaceOperationKind.ChangeGroupName,
                    string.Empty,
                    string.Empty,
                    name,
                    0,
                    0,
                    false,
                    Guid.Empty,
                    []),
                ct).ConfigureAwait(true);
            if (nameResult.Status != OpStatus.Ok)
            {
                return nameResult.Status;
            }
        }

        if (pickedAvatar && avatarObjectId != Guid.Empty)
        {
            ChannelToolResult avatarResult = await _session.ChannelTools.RunOperationAsync(
                new ChannelToolExecutionRequest(
                    room.RoomId,
                    Guid.Empty,
                    Guid.Empty,
                    ChannelWorkspaceOperationKind.ChangeGroupAvatar,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    512,
                    0,
                    false,
                    avatarObjectId,
                    []),
                ct).ConfigureAwait(true);
            if (avatarResult.Status != OpStatus.Ok)
            {
                return avatarResult.Status;
            }
        }

        return OpStatus.Ok;
    }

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

    partial void OnActiveRoomIdChanged(Guid value)
    {
        _ = value;
        this.Board.DropDraft();

        // Read from the cache by the id, so no other property says that they changed.
        this.RaiseMuteState();
        this.NotifyMarkerRightsChanged();
    }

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
        => _cache.FindRoom(roomId) is { BlocksSharing: true };

    /// <summary>Active room title in the chat header.</summary>
    [ObservableProperty]
    public partial string ActiveRoomTitle { get; set; } = string.Empty;

    /// <summary>Active room subtitle (member count or channel description; empty for a direct chat).</summary>
    [ObservableProperty]
    public partial string ActiveRoomSubtitle { get; set; } = string.Empty;

    /// <summary>Avatar initials for the active room header.</summary>
    [ObservableProperty]
    public partial string ActiveRoomInitials { get; set; } = "NX";

    /// <summary>Avatar palette index for the active room header.</summary>
    [ObservableProperty]
    public partial int ActiveRoomColorIndex { get; set; }

    /// <summary>True when the active room is an omnichannel customer conversation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirectRoom))]
    [NotifyPropertyChangedFor(nameof(IsActiveRoomSharingBlocked))]
    public partial bool IsOmnichannelRoom { get; set; }

    partial void OnIsOmnichannelRoomChanged(bool value)
    {
        _ = value;
        this.DetailsDrawer.NotifyRoomKindChanged();
        this.Relationship.NotifyRoomKindChanged();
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

    /// <summary>True when the active overseen room was deleted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverseeBannerText))]
    public partial bool IsOverseenRoomDeleted { get; private set; }

    partial void OnIsOverseeReadOnlyChanged(bool value)
    {
        _ = value;
        this.DetailsDrawer.NotifyRoomKindChanged();
    }

    /// <summary>True when the member may not post in the active room.</summary>
    [ObservableProperty]
    public partial bool IsPostingRestricted { get; set; }

    /// <summary>True when an administrator closed the active room.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeRoomSettings))]
    public partial bool IsRoomClosed { get; set; }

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
    public string OverseeBannerText
        => this.IsOverseenRoomDeleted
            ? $"{_loc.OverseeDeletedRoom}. {_loc.OverseeBannerText}"
            : _loc.OverseeBannerText;
}

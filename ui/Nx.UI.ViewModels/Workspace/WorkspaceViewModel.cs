// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Main 3-pane workspace ViewModel managing Internal Chat and Omnichannel Inbox for a single isolated server scope.
/// </summary>
public sealed partial class WorkspaceViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Action? _onBadgeCountsChanged;
    private readonly IFilePickerService _filePickerService;
    private readonly Func<Guid, Task>? _onOpenMemberProfile;

    private readonly RoomStateCache _cache = new();
    private readonly RoomListLoads _listLoads = new();
    private bool _connectionDroppedDuringResync;
    private readonly WorkspacePreferenceState _preferences = new();
    private readonly AvatarBytesHydrator _avatars;
    private ISessionConnectionWorkspaceSession? _connection;
    private int _resyncRunning;
    private bool _firstLoadDone;
    private Guid _openedFromCacheOnly;
    private readonly ConversationLabelManagerViewModel _labels;
    private readonly ConversationLabelManagerViewModel _omnichannelLabels;
    private readonly RoomMuteCoordinator _muteCoordinator;
    private readonly RoomDraftStore _draftStore = new();
    private bool _disposed;
    private readonly Func<ConversationMemberItem, ConversationMemberItem>? _memberName;

    /// <summary>Initializes a new <see cref="WorkspaceViewModel"/>.</summary>
    public WorkspaceViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        IFilePickerService filePickerService,
        TimeProvider? time = null,
        Action? onBadgeCountsChanged = null,
        Func<Task<string?>>? clipboardTextProvider = null,
        Action<Guid, string, string>? onIncomingNotificationCandidate = null,
        Func<Guid, Task>? onOpenMemberProfile = null,
        Func<string, Task>? clipboardTextWriter = null,
        Func<Task<IReadOnlyList<PickedMediaFile>>>? clipboardMediaProvider = null,
        Func<bool, Task>? captureScreenRequested = null,
        Func<byte[], Task>? clipboardImageWriter = null,
        IVideoPlaybackService? videoPlayback = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(filePickerService);

        _session = session;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time ?? TimeProvider.System;
        _onBadgeCountsChanged = onBadgeCountsChanged;
        _filePickerService = filePickerService;
        _onOpenMemberProfile = onOpenMemberProfile;
        _muteCoordinator = new RoomMuteCoordinator(_session, _cache.RoomList, _time, _dispatcher.Post, this.OnRoomPreferencesApplied);

        _cache.Held += kept => _ = _session.SaveKeptMessageAsync(kept, CancellationToken.None);
        _cache.Released += kept => _ = _session.RemoveKeptMessageAsync(kept.Message.RoomId, kept.Message.ClientMessageId, CancellationToken.None);
        _cache.Time = _time;
        if (_session is IMemberNameWorkspaceSession names)
        {
            _cache.Name = names.WithMemberName;
            _cache.RoomList.Name = names.WithMemberName;
            _memberName = names.WithMemberName;
            names.MemberNamesChanged += this.OnSessionMemberNamesChanged;
        }

        _session.MessageReceived += this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated += this.OnSessionRoomReadStateUpdated;
        _session.LabelsChanged += this.OnSessionLabelsChanged;
        // Subscribed after the mute coordinator, so preferences are already merged when the rooms are applied.
        _session.RoomPreferencesChanged += this.OnSessionRoomsSynced;
        _session.RoomRemoved += this.OnSessionRoomRemoved;
        _session.OmnichannelLabelsChanged += this.OnSessionOmnichannelLabelsChanged;
        _session.OmnichannelConversationChanged += this.OnSessionOmnichannelConversationChanged;
        _session.ChannelAccountNoticesChanged += this.OnSessionChannelAccountNoticesChanged;
        _session.QuickRepliesChanged += this.OnSessionQuickRepliesChanged;
        _session.OmnichannelPermissionsChanged += this.OnSessionOmnichannelPermissionsChanged;
        _session.ContactsChanged += this.OnSessionContactsChanged;
        _session.OmnichannelMessagesCaughtUp += this.OnSessionOmnichannelMessagesCaughtUp;
        _session.OmnichannelConversationGone += this.OnSessionOmnichannelConversationGone;
        _session.OrganizationAdminChanged += this.OnSessionOrganizationAdminChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;

        _labels = new(
            _session,
            _loc,
            () => this.GetRoomsForSection(WorkspaceSection.InternalChat),
            this.OnPersonalLabelsOrFiltersChanged);
        _omnichannelLabels = new(
            new OmnichannelOrganizationLabelSessionAdapter(_session),
            _loc,
            () => this.GetRoomsForSection(WorkspaceSection.Omnichannel),
            this.OnOmnichannelLabelsOrFiltersChanged,
            isOrganizationScoped: true,
            saveFailureText: this.OmnichannelTagErrorFor)
        {
            CanManage = (_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty).CanAssign,
        };
        _avatars = new AvatarBytesHydrator(_session, _dispatcher);
        this.Contacts = new ContactsViewModel(
            _session,
            _loc,
            _time,
            () => _cache.Rooms,
            () =>
            {
                List<ConversationLabelItem> list = new(_labels.Items.Count);
                for (int i = 0; i < _labels.Items.Count; i++)
                {
                    ConversationLabelOptionViewModel opt = _labels.Items[i];
                    list.Add(new ConversationLabelItem
                    {
                        LabelId = opt.LabelId,
                        Name = opt.Name,
                        ColorIndex = (byte)opt.ColorIndex,
                        SortOrder = opt.SortOrder,
                        RoomIds = opt.RoomIds,
                    });
                }

                return list;
            },
            peerMemberId => this.ActionBanner.RunAsync(
                async () => await this.StartDirectChatAsync(peerMemberId).ConfigureAwait(true) ? OpStatus.Ok : OpStatus.Fault),
            id => _onOpenMemberProfile is null ? Task.CompletedTask : _onOpenMemberProfile(id),
            this.OpenGroupFromContactsAsync,
            this.LeaveGroupFromContactsAsync,
            this.OnContactsSnapshotApplied,
            this.RequestAvatar,
            this.TryGetAvatar,
            this.ActionBanner);
        this.Room = new ActiveRoomViewModel(
            _session,
            _cache,
            _dispatcher,
            _loc,
            _time,
            this.Navigation,
            _preferences,
            _avatars,
            this.Contacts,
            _labels,
            _omnichannelLabels,
            _filePickerService,
            this.OmnichannelActions,
            onOpenMemberProfile);
        this.CustomerInfo = new CustomerInfoViewModel(
            _session,
            _cache,
            _loc,
            _time,
            this.Navigation,
            this.Room,
            _preferences,
            clipboardTextWriter,
            this.ActionBanner);
        this.CustomerInfo.ListInvalidated += this.RefreshConversationList;
        this.MessageTimeline = new MessageTimelineViewModel(
            _session,
            _cache,
            _dispatcher,
            _loc,
            _time,
            this.Navigation,
            this.Room,
            _preferences,
            this.CustomerInfo,
            _labels,
            new AttachmentActions(_session, _cache.SideSets, this.Room, _filePickerService, videoPlayback, _loc, this.ActionBanner),
            clipboardTextWriter,
            clipboardImageWriter,
            onOpenMemberProfile,
            onIncomingNotificationCandidate,
            id => this.SelectRoomAsync(id),
            url => this.OpenExternalUriRequested?.Invoke(url),
            this.ActionBanner);
        this.MessageTimeline.ListInvalidated += this.RefreshConversationList;
        SidebarMessageSearchViewModel messageSearch = new(_session, _loc, _time, new MessageJumpCoordinator(this.Room, id => this.SelectRoomAsync(id), this.MessageTimeline.TryJumpToMessage, this.MessageTimeline.LoadMessageWindowAsync), _cache.FindRoom, () => this.Navigation.ActiveSection, () => { if (this.Navigation.IsCompactLayout) { this.Navigation.IsMobileConversationOpen = true; } });
        this.ConversationList = new ConversationListViewModel(
            _session,
            _cache,
            _draftStore,
            _loc,
            _time,
            this.Navigation,
            this.Room,
            _avatars,
            this.Contacts,
            this.CustomerInfo,
            _labels,
            _omnichannelLabels,
            messageSearch);
        this.ConversationList.ConversationPicked += this.OnConversationPicked;
        this.ConversationList.Refreshed += this.OnConversationListRefreshed;
        this.MessageComposer = new MessageComposerViewModel(
            _session,
            _cache,
            _loc,
            _time,
            this.Navigation,
            this.Room,
            _preferences,
            _draftStore,
            this.CustomerInfo,
            _filePickerService,
            clipboardTextProvider,
            clipboardMediaProvider,
            captureScreenRequested);
        this.MessageComposer.MessageSent += this.MessageTimeline.AppendOrReplaceMessage;
        this.MessageComposer.SendCompleted += this.MessageTimeline.RequestScrollToBottom;
        this.MessageComposer.ListInvalidated += this.RefreshConversationList;
        this.MessageTimeline.QuoteReplyRequested += this.MessageComposer.StartQuoteReply;
        this.CustomerInfo.RoomUpdated += this.UpdateCachedRoom;
        this.CustomerInfo.ChannelOpened += this.OpenCustomerChannelAsync;
        this.CustomerInfo.PermissionsChanged += this.OnOmnichannelPermissionsApplied;
        this.CustomerInfo.AccountNoticesChanged += this.Room.NotifyMarkerRightsChanged;
        this.Room.ListInvalidated += this.RefreshConversationList;
        this.Room.RoomUpdated += this.UpdateCachedRoom;
        this.Room.ManagementSaved += this.ApplyRoomManagementSaved;
        this.Room.HistoryCleared += this.ApplyRoomHistoryCleared;
        this.Room.RoomLeft += this.RemoveActiveRoomFromListAsync;
        this.CreateGroupModal = new CreateGroupModalViewModel(_session, _loc, () => this.Account.MemberId, ct => _filePickerService.PickImageAsync(ct), created => _cache.InsertRoom(0, created), this.OpenCreatedGroupAsync, _ => this.ReloadRoomsAndContactsFromPushAsync());
        this.NewDirectChatModal = new NewDirectChatModalViewModel(_session, _loc, () => this.Account, this.StartDirectChatAsync, id => this.Contacts.GetRelationship(id), (id, greeting) => this.Room.Relationship.SendFriendRequestToPeerAsync(this.NewDirectChatModal!.Notice, id, greeting, "directory"), () => this.Contacts.RefreshAsync());
        this.ForwardLateNotices();
        this.AttachSessionEvents();
    }

    /// <summary>Raised when the View should open an external HTTP/HTTPS/mailto link in the system browser.</summary>
    public event Action<string>? OpenExternalUriRequested;

    /// <summary>Section, compact layout, open mobile screens, details pane and bottom bar.</summary>
    public WorkspaceNavigationViewModel Navigation { get; } = new();

    /// <summary>The open room.</summary>
    public ActiveRoomViewModel Room { get; }

    /// <summary>The customer behind an omnichannel room and the member's omnichannel rights.</summary>
    public CustomerInfoViewModel CustomerInfo { get; }

    /// <summary>The sidebar conversation list.</summary>
    public ConversationListViewModel ConversationList { get; }

    /// <summary>The message timeline of the open room.</summary>
    public MessageTimelineViewModel MessageTimeline { get; }

    /// <summary>The composer of the open room.</summary>
    public MessageComposerViewModel MessageComposer { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Agent receive status of the signed-in member and the supervisor team view.</summary>
    public AgentAvailabilityViewModel AgentStatus => field ??= new(_session, _dispatcher);

    /// <summary>Create Group modal: invite-only group with selected colleagues and optional avatar.</summary>
    public CreateGroupModalViewModel CreateGroupModal { get; }

    /// <summary>New 1-1 Direct Chat colleague picker with friend-request actions.</summary>
    public NewDirectChatModalViewModel NewDirectChatModal { get; }

    /// <summary>Intra-organization Contacts, Joined Groups, Friend Requests &amp; Group Invitations controller.</summary>
    public ContactsViewModel Contacts { get; }

    /// <summary>"Messages from strangers" of this account.</summary>
    internal StrangerMessagesSetting StrangerMessages => field ??= new StrangerMessagesSetting(_session);

    /// <summary>Signed-in account and server descriptor for this scope.</summary>
    public ServerAccountDescriptor Account => _session.Account;

    /// <summary>Active workspace session.</summary>
    public IWorkspaceSession Session => _session;

    private void NotifySharingBlockedSurfaces()
    {
        this.Room.NotifySharingBlockedChanged();
        this.MessageTimeline.SharedMedia.NotifySharingBlockedChanged();
        this.MessageTimeline.RefreshPhotoViewerSharing();
    }

    private void OnRoomPreferencesApplied()
    {
        this.Room.NotifyMuteStateChanged();
        this.RefreshConversationList();
        bool blocked = this.Room.IsRoomSharingBlocked(this.Room.ActiveRoomId);
        this.NotifySharingBlockedSurfaces();
        this.Room.RoomActions.SharingBlocked.IsBlocked = _cache.FindRoom(this.Room.ActiveRoomId)?.IsSharingBlocked ?? false;
        if (this.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Any(e => e.IsSharingBlocked != blocked))
        {
            if (_cache.FindRoom(this.Room.ActiveRoomId) is { } room)
            {
                this.MessageTimeline.RebuildTimeline(room);
            }
        }
    }

    private void UpdateCachedRoom(ConversationRoomItem updated)
    {
        bool wasBlocked = this.Room.IsRoomSharingBlocked(updated.RoomId);
        _cache.UpdateRoom(updated);
        this.NotifySharingBlockedSurfaces();
        if (updated.RoomId == this.Room.ActiveRoomId && wasBlocked != this.Room.IsRoomSharingBlocked(updated.RoomId))
        {
            this.MessageTimeline.RebuildTimeline(updated);
        }
    }

    /// <summary>Whether to apply a subtle tint to the timeline background.</summary>
    [ObservableProperty]
    public partial bool UseConversationTintBackground { get; set; }

    /// <summary>Updates compact-layout mode and resets mobile-only overlays when returning to desktop width.</summary>
    public void SetCompactLayout(bool isCompact)
    {
        if (this.Navigation.IsCompactLayout == isCompact)
        {
            return;
        }

        this.Navigation.IsCompactLayout = isCompact;
        if (!isCompact)
        {
            this.Navigation.IsMobileDetailsOpen = false;
            this.MessageComposer.Panels.CloseAll();
            if (this.Navigation.ActiveSection == WorkspaceSection.PersonalMe)
            {
                _ = this.SwitchSectionAsync(WorkspaceSection.InternalChat);
            }
        }
    }

    /// <summary>Applies live user preferences from <see cref="Settings.SettingsViewModel"/>.</summary>
    public void ApplyPreferences(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        WorkspacePreferences previous = _preferences.Current;
        WorkspacePreferences next = WorkspacePreferences.From(preferences);
        bool onlineStatusChanged = previous.ShowOnlineStatus != next.ShowOnlineStatus;
        bool preloadChanged = previous.AutoPreloadMediaOnSync != next.AutoPreloadMediaOnSync;

        this.UseConversationTintBackground = preferences.UseConversationTintBackground;
        _preferences.Current = next;

        this.MessageComposer.ApplyPreferences(previous, preferences.SendOnEnter);

        if (onlineStatusChanged && _cache.ActiveMembers.Count > 0)
        {
            this.Room.RoomMembers.Rebuild(_cache.ActiveMembers, this.Room.CanManageActiveRoom);
        }

        if (preloadChanged)
        {
            ConversationRoomItem? activeRoom = _cache.FindRoom(this.Room.ActiveRoomId);
            if (activeRoom is not null)
            {
                this.MessageTimeline.RebuildTimeline(activeRoom);
            }
        }
    }

    /// <summary>
    /// Loads rooms and quick replies for this isolated server scope: first from the local store (disk),
    /// then from the network, which replaces the cached data.
    /// </summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        bool renderedFromCache = await this.RenderCachedWorkspaceAsync(ct).ConfigureAwait(true);
        if (!this.IsSessionOnline)
        {
            return;
        }

        if (!renderedFromCache)
        {
            await this.LoadNetworkWorkspaceAsync(false, ct).ConfigureAwait(true);
            return;
        }

        try
        {
            await this.LoadNetworkWorkspaceAsync(true, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Network failure: the cached UI rendered in phase 1 stays intact.
        }
    }

    private async Task<bool> RenderCachedWorkspaceAsync(CancellationToken ct)
    {
        try
        {
            bool hasRooms = false;
            await _listLoads.RunAsync(
                    async token =>
                    {
                        using RoomReload reload = _cache.BeginReload();
                        IReadOnlyList<ConversationRoomItem> cachedRooms = await _session.LoadCachedRoomsAsync(token).ConfigureAwait(true);
                        if (cachedRooms.Count > 0 && !_disposed)
                        {
                            hasRooms = true;
                            _cache.ReplaceMetadata(this.WithOverseenRoom(_cache.Reconcile(cachedRooms, reload)), _cache.QuickReplies);
                        }
                    },
                    asksServer: false,
                    ct)
                .ConfigureAwait(true);
            IReadOnlyList<ConversationLabelItem> cachedLabels = await _session.LoadCachedLabelsAsync(ct).ConfigureAwait(true);
            IReadOnlyDictionary<Guid, string> savedPaths = await _session.LoadSavedAttachmentPathsAsync(ct).ConfigureAwait(true);
            _cache.LoadSavedAttachmentPaths(savedPaths);
            _cache.Restore(await _session.LoadKeptMessagesAsync(ct).ConfigureAwait(true) ?? []);
            if (_preferences.Current.AutoRestoreDrafts)
            {
                IReadOnlyDictionary<Guid, RoomDraftState> drafts = await _session.LoadDraftsAsync(ct).ConfigureAwait(true);
                _draftStore.Load(drafts);
            }

            if (!hasRooms)
            {
                return false;
            }

            this.Room.NotifySharingBlockedChanged();
            this.ConversationList.Labels.ApplyLabels(cachedLabels);
            this.ConversationList.RebuildFilterTabs();
            this.RefreshConversationList();

            await this.OpenFirstRoomAsync(true, ct).ConfigureAwait(true);

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is an optimization: a failed disk read falls through to the network path.
            return false;
        }
    }

    private async Task LoadNetworkWorkspaceAsync(bool renderedFromCache, CancellationToken ct)
    {
        (bool applied, ConversationRoomItem? openBefore) = await this.ReloadRoomListAsync(ct).ConfigureAwait(true);
        if (!applied)
        {
            // The connection dropped or the workspace closed; the resync after a reconnect loads everything.
            return;
        }

        LoadQuickRepliesResult repliesResult = await _session.LoadQuickRepliesAsync(ct).ConfigureAwait(true);
        IReadOnlyList<QuickReplyTemplate> replies = repliesResult?.Templates ?? [];
        if (repliesResult is not null && repliesResult.Status is not (OpStatus.Ok or OpStatus.Forbidden))
        {
            this.OmnichannelActions().ShowError(OmnichannelAction.Load, Guid.Empty, _loc.OmnichannelLoadFailed);
        }
        else
        {
            this.OmnichannelActions().ClearError(OmnichannelAction.Load, Guid.Empty);
        }
        IReadOnlyList<ConversationLabelItem> labels = await _session.LoadLabelsAsync(ct).ConfigureAwait(true);
        IReadOnlyList<ConversationLabelItem> omnichannelLabels = await _session.LoadOmnichannelLabelsAsync(ct).ConfigureAwait(true);
        this.CustomerInfo.ApplyChannelAccountNotices(await _session.LoadChannelAccountNoticesAsync(ct).ConfigureAwait(true));

        this.CustomerInfo.ApplyOmnichannelPermissions(_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty);
        _cache.ReplaceQuickReplies(replies);
        this.Room.NotifySharingBlockedChanged();
        this.MessageComposer.ShowQuickReplies(replies);
        this.ConversationList.Labels.ApplyLabels(labels);
        this.ConversationList.OmnichannelLabels.ApplyLabels(omnichannelLabels);
        await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);

        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        this.CustomerInfo.OmnichannelAssignment.RefreshLocalizedText();
        this.Room.GroupParticipants.RefreshLocalizedText();
        this.MessageTimeline.History.RefreshLocalizedText();
        this.MessageComposer.Autocomplete.ChannelMentionPicker.RefreshLocalizedText();

        if (renderedFromCache)
        {
            // Persist the composer text, then make every other room load its changes when it is opened.
            this.MessageComposer.SaveActiveDraft();
            _cache.ClearMessages(this.Room.ActiveRoomId);
        }

        if (this.Room.ActiveRoomId != Guid.Empty)
        {
            await this.RefreshOpenRoomAsync(openBefore, ct).ConfigureAwait(true);
        }
        else
        {
            await this.OpenFirstRoomAsync(false, ct).ConfigureAwait(true);
        }

        _firstLoadDone = true;
    }

    // One load of the list at a time, from the request until its rooms are applied.
    private async Task<(bool Applied, ConversationRoomItem? OpenBefore)> ReloadRoomListAsync(CancellationToken ct)
    {
        bool applied = false;
        ConversationRoomItem? openBefore = null;
        await _listLoads.RunAsync(
                async token =>
                {
                    using RoomReload reload = _cache.BeginReload();
                    IReadOnlyList<ConversationRoomItem> rooms = await _session.LoadRoomsAsync(token).ConfigureAwait(true);
                    token.ThrowIfCancellationRequested();
                    if (_disposed)
                    {
                        return;
                    }

                    openBefore = _cache.FindRoom(this.Room.ActiveRoomId);
                    _cache.ReplaceMetadata(this.WithOverseenRoom(_cache.Reconcile(rooms, reload)), _cache.QuickReplies);
                    applied = true;
                },
                asksServer: true,
                ct)
            .ConfigureAwait(true);
        return (applied, openBefore);
    }

    // An overseen room is never in the member's own list, so no list can say it is gone. The viewer can still show one.
    private IReadOnlyList<ConversationRoomItem> WithOverseenRoom(IReadOnlyList<ConversationRoomItem> rooms)
    {
        Guid viewed = this.MessageTimeline.PhotoViewer.IsOpen ? this.MessageTimeline.PhotoViewerRoomId : Guid.Empty;
        foreach (Guid roomId in (ReadOnlySpan<Guid>)[this.Room.ActiveRoomId, viewed])
        {
            if (_cache.FindRoom(roomId) is { IsOverseeReadOnly: true } open && !rooms.Any(r => r.RoomId == open.RoomId))
            {
                rooms = [open, .. rooms];
            }
        }

        return rooms;
    }

    private void OnSessionOmnichannelConversationGone(Guid roomId)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _cache.RemoveRoom(roomId);
            if (this.Room.ActiveRoomId == roomId)
            {
                this.CloseGoneRoom(roomId);
            }
            else
            {
                this.RefreshConversationList();
            }
        });

    // Only the first load chooses a room, and only where the timeline shows beside the list.
    private Task OpenFirstRoomAsync(bool cacheOnly, CancellationToken ct)
        => !_firstLoadDone
            && !this.Navigation.IsCompactLayout
            && this.Room.ActiveRoomId == Guid.Empty
            && this.ConversationList.Conversations.Count > 0
                ? this.SelectRoomCoreAsync(this.ConversationList.Conversations[0].RoomId, cacheOnly, ct)
                : Task.CompletedTask;

    // Loading the data again is not opening a room: section, screen, drawer, scroll position and composer stay.
    private async Task RefreshOpenRoomAsync(ConversationRoomItem? before, CancellationToken ct)
    {
        Guid roomId = this.Room.ActiveRoomId;
        if (_cache.FindRoom(roomId) is not { } room)
        {
            this.CloseGoneRoom(roomId);
            return;
        }

        this.Room.ShowRoomChange(before?.RoomId == roomId ? before : room, room);
        this.MessageTimeline.History.SetRoom(room);
        this.CustomerInfo.NotifyFriendRequestAvailability();
        this.Room.Relationship.Refresh();

        using RoomLoad load = _cache.BeginLoad(roomId);
        IReadOnlyList<ChatMessageItem> held = _cache.CopyMessages(roomId);
        IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
        bool loadFailed = _session.LastMessageLoadFailed(roomId);
        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true);
        if (this.Room.ActiveRoomId != roomId || _cache.FindRoom(roomId) is not { } current)
        {
            return;
        }

        _cache.SetActiveMembers(members);
        this.MessageTimeline.ShowReloadedMessages(current, held, load.Filter(loaded), fromLocalStore: false, loadFailed);
        await this.RefreshRoomDetailsAsync(current, members, reload: true, ct).ConfigureAwait(true);
        // The list may count messages that the failed load did not bring.
        if (!loadFailed)
        {
            await this.MessageTimeline.MarkSeenRoomAsync(ct).ConfigureAwait(true);
        }

        if (_openedFromCacheOnly == roomId)
        {
            // The open that the disk read started is completed here.
            _openedFromCacheOnly = Guid.Empty;
            await this.ConversationList.ClearManualUnreadOnOpenAsync(current, ct).ConfigureAwait(true);
            await this.MessageComposer.ClipboardLink.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
        }
    }

    // As a pushed removal, but the draft is kept: a room that is only missing from a list may come back.
    private void CloseGoneRoom(Guid roomId)
    {
        WorkspaceSection section = this.Room.IsOmnichannelRoom ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat;
        bool onScreen = this.IsSectionOnScreen(section);
        this.MessageComposer.LeaveActiveRoom();
        _cache.ForgetMessages(roomId);
        this.CloseActiveRoom(closeDetails: true);
        this.MessageComposer.RestoreDraftForRoom(Guid.Empty);
        this.RefreshConversationList();
        if (onScreen)
        {
            this.RemovedRoomNotice.Show();
        }
    }

    private bool IsSectionOnScreen(WorkspaceSection section)
        => this.Navigation.ActiveSection == section
            && (!this.Navigation.IsCompactLayout || this.Navigation.IsMobileConversationOpen);

    private void OnSessionOmnichannelMessagesCaughtUp(Guid roomId)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _ = this.ShowCaughtUpMessagesAsync(roomId);
            }
        });

    // The changes are in the local store already, so no request goes to the server.
    private async Task ShowCaughtUpMessagesAsync(Guid roomId)
    {
        if (!_cache.HasLoadedMessages(roomId))
        {
            return;
        }

        if (this.Room.ActiveRoomId != roomId)
        {
            _cache.ForgetMessages(roomId);
            return;
        }

        using RoomLoad load = _cache.BeginLoad(roomId);
        IReadOnlyList<ChatMessageItem> held = _cache.CopyMessages(roomId);
        IReadOnlyList<ChatMessageItem> stored = await _session.LoadCachedMessagesAsync(roomId).ConfigureAwait(true);
        if (_disposed || this.Room.ActiveRoomId != roomId || _cache.FindRoom(roomId) is not { } room)
        {
            _cache.ForgetMessages(roomId);
            return;
        }

        this.MessageTimeline.ShowReloadedMessages(room, held, load.Filter(stored), fromLocalStore: true, loadFailed: false);
        this.MessageTimeline.SharedMedia.Rebuild(roomId);
        await this.MessageTimeline.MarkSeenRoomAsync().ConfigureAwait(true);
    }

    /// <summary>Clears cached room timelines and performs a fresh synchronization from the active session.</summary>
    public async Task SyncWorkspaceAsync(CancellationToken ct = default)
    {
        _cache.ClearMessages(this.Room.ActiveRoomId);
        await this.InitializeAsync(ct).ConfigureAwait(true);
        await this.StrangerMessages.LoadAsync().ConfigureAwait(true);

        // Asked for by the member, unlike a reconnect: the drawer and the search of the room start over.
        this.Room.DetailsDrawer.SubPane = DetailsSubPane.Overview;
        this.MessageTimeline.InChatSearch.Reset();
    }

    /// <summary>Selects a room, saves outgoing drafts, loads messages, and restores the target draft.</summary>
    public Task SelectRoomAsync(Guid roomId, CancellationToken ct = default)
        => this.SelectRoomCoreAsync(roomId, false, ct);

    private async Task SelectRoomCoreAsync(Guid roomId, bool cacheOnly, CancellationToken ct)
    {
        if (this.Room.ActiveRoomId != Guid.Empty && this.Room.ActiveRoomId != roomId)
        {
            this.MessageComposer.LeaveActiveRoom();
        }

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return;
        }

        this.Room.ShowIdentity(room);

        // Now, not after the load: an answer about the room that was open must not be shown in this one.
        this.Room.ForgetSaveFailures();
        this.MessageTimeline.History.SetRoom(room);
        this.CustomerInfo.CustomerChannels.Refresh();
        this.Room.ShowSendState(room);
        this.CustomerInfo.NotifyFriendRequestAvailability();
        this.Room.ShowPinnedAndSubtitle(room);

        this.CustomerInfo.ShowRoom(room);

        _firstLoadDone = true;
        _openedFromCacheOnly = cacheOnly ? roomId : Guid.Empty;
        this.MessageTimeline.IsAtBottom = true;
        this.MessageTimeline.FloatingNewMessageCount = 0;
        this.Navigation.IsMobileConversationOpen = true;

        this.ConversationList.Select(roomId);

        this.MessageComposer.RestoreDraftForRoom(roomId);
        this.Room.Relationship.Refresh();

        if (!_cache.HasLoadedMessages(roomId))
        {
            // What is removed or cleared from here on stays gone, whatever the reads answer.
            using RoomLoad load = _cache.BeginLoad(roomId);
            IReadOnlyList<ChatMessageItem> shown = [];

            // Cache-first: render what is on disk before any network call.
            IReadOnlyList<ChatMessageItem> cachedMessages = await _session.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(true);
            IReadOnlyList<ConversationMemberItem> cachedMembers = await _session.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(true);
            if (cachedMessages.Count > 0 && !load.IsCleared && this.Room.ActiveRoomId == roomId)
            {
                // A row pushed before the disk read stays, also when the server's page does not have it.
                if (!_cache.HasLoadedMessages(roomId))
                {
                    HashSet<Guid> pushed = [.. _cache.CopyMessages(roomId).Select(static m => m.MessageId)];
                    shown = [.. cachedMessages.Where(m => !pushed.Contains(m.MessageId))];
                    _cache.SetRoomMessages(roomId, cachedMessages);
                }

                _cache.SetActiveMembers(cachedMembers);
                this.MessageTimeline.RebuildTimeline(room);
                this.MessageTimeline.RequestScrollToBottom();
            }
            else if (_cache.HasKept(roomId) && this.Room.ActiveRoomId == roomId)
            {
                // Nothing on disk but what only this device holds: show that, without counting the room as loaded.
                this.MessageTimeline.RebuildTimeline(room);
            }

            if (cacheOnly)
            {
                return;
            }

            IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
            if (_cache.FindRoom(roomId) is null)
            {
                return;
            }

            bool loadFailed = _session.LastMessageLoadFailed(roomId);
            IReadOnlyList<ChatMessageItem> page = load.Filter(loaded);
            // The rule of a reload, where only what the disk read put on screen can be taken away.
            _ = _cache.ApplyReloadedMessages(roomId, shown, page, keepOlder: false, keepNewer: false, keepAll: loadFailed);
            if (!loadFailed)
            {
                this.MessageTimeline.PhotoViewerPageLoaded(roomId, page);
            }
        }
        else if (cacheOnly)
        {
            return;
        }

        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true);
        if (this.Room.ActiveRoomId != roomId)
        {
            return;
        }

        _cache.SetActiveMembers(members);

        this.MessageTimeline.RebuildTimeline(room);
        this.MessageTimeline.RequestScrollToBottom();
        this.MessageComposer.RefreshQuoteAuthor();
        await this.RefreshRoomDetailsAsync(room, members, reload: false, ct).ConfigureAwait(true);

        await this.MessageTimeline.MarkRoomReadIfNeededAsync(room, ct).ConfigureAwait(true);
        await this.ConversationList.ClearManualUnreadOnOpenAsync(room, ct).ConfigureAwait(true);

        await this.MessageComposer.ClipboardLink.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
    }

    /// <summary>Changes the signed-in member's own password on the active session.</summary>
    public Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
        => _session.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions, ct);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _listLoads.Dispose();
        this.DetachConnection();
        _session.MessageReceived -= this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated -= this.OnSessionRoomReadStateUpdated;
        _session.LabelsChanged -= this.OnSessionLabelsChanged;
        _session.RoomPreferencesChanged -= this.OnSessionRoomsSynced;
        _session.RoomRemoved -= this.OnSessionRoomRemoved;
        _session.OmnichannelLabelsChanged -= this.OnSessionOmnichannelLabelsChanged;
        _session.OmnichannelConversationChanged -= this.OnSessionOmnichannelConversationChanged;
        _session.ChannelAccountNoticesChanged -= this.OnSessionChannelAccountNoticesChanged;
        _session.QuickRepliesChanged -= this.OnSessionQuickRepliesChanged;
        _session.OmnichannelPermissionsChanged -= this.OnSessionOmnichannelPermissionsChanged;
        _session.ContactsChanged -= this.OnSessionContactsChanged;
        _session.OmnichannelMessagesCaughtUp -= this.OnSessionOmnichannelMessagesCaughtUp;
        _session.OmnichannelConversationGone -= this.OnSessionOmnichannelConversationGone;
        _session.OrganizationAdminChanged -= this.OnSessionOrganizationAdminChanged;
        if (_session is IMemberNameWorkspaceSession names)
        {
            names.MemberNamesChanged -= this.OnSessionMemberNamesChanged;
        }

        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Room.Presence.Dispose();
        this.Room.ReplyWindow.Dispose();
        _muteCoordinator.Dispose();
        this.CustomerInfo.Dispose();
        this.Room.GroupParticipants.Dispose();
        this.MessageTimeline.Dispose();
        this.MessageComposer.Dispose();
        await _session.DisposeAsync().ConfigureAwait(true);
    }

    private void RefreshConversationList() => this.ConversationList.RefreshConversationList();

    private void NotifyBadgeCounts() => _onBadgeCountsChanged?.Invoke();

    private void OnConversationListRefreshed()
    {
        // Every way a room goes ends here; the viewer of that room closes, whichever room is shown.
        this.MessageTimeline.RefreshPhotoViewer();

        // A phone showing the list has no selected row, or tapping the room left behind would do nothing.
        if (this.Navigation.IsCompactLayout && !this.Navigation.IsMobileConversationOpen)
        {
            this.ConversationList.ClearSelection();
        }

        this.CustomerInfo.CustomerChannels.Refresh();
        this.NotifyBadgeCounts();
        _muteCoordinator.Rearm();
    }

    private void OnConversationPicked(Guid roomId)
    {
        if (roomId == this.Room.ActiveRoomId)
        {
            if (this.Navigation.IsCompactLayout && !this.Navigation.IsMobileConversationOpen)
            {
                this.Navigation.IsMobileDetailsOpen = false;
                this.Navigation.IsMobileConversationOpen = true;
            }

            return;
        }

        _dispatcher.Post(() =>
        {
            if (!_disposed && roomId != this.Room.ActiveRoomId)
            {
                _ = this.SelectRoomFromUIAsync(roomId);
            }
        });
    }

    private IOmnichannelActions OmnichannelActions() => this.CustomerInfo;

    private string OmnichannelTagErrorFor(OpStatus status) => this.CustomerInfo.OmnichannelErrorFor(status, OmnichannelErrorKind.Tag);

    private void OnOmnichannelPermissionsApplied()
    {
        this.ConversationList.OmnichannelLabels.CanManage = this.CustomerInfo.CanAssignOmnichannel;
        this.Room.NotifyMarkerRightsChanged();
        this.MessageComposer.NotifyPermissionsChanged();
        if (_cache.FindRoom(this.Room.ActiveRoomId) is { Section: WorkspaceSection.Omnichannel } activeRoom)
        {
            this.MessageTimeline.RebuildTimeline(activeRoom);
        }
    }

    private async Task RefreshRoomDetailsAsync(
        ConversationRoomItem room,
        IReadOnlyList<ConversationMemberItem> members,
        bool reload,
        CancellationToken ct)
    {
        DetailsSubPane pane = this.Room.DetailsDrawer.SubPane;
        this.Room.ShowDetails(room, members);
        if (reload)
        {
            this.Room.DetailsDrawer.SubPane = pane;
        }

        await this.CustomerInfo.LoadDetailsAsync(room, ct).ConfigureAwait(true);
        this.MessageTimeline.SharedMedia.Rebuild(room.RoomId);
        if (!reload)
        {
            this.MessageTimeline.InChatSearch.Reset();
        }

        await this.Room.LoadDetailsAsync(room, ct).ConfigureAwait(true);
    }

    private IReadOnlyList<ConversationRoomItem> GetRoomsForSection(WorkspaceSection section)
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

    private void OnPersonalLabelsOrFiltersChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null && room.Section != WorkspaceSection.Omnichannel)
        {
            this.Room.QuickLabels.Rebuild(room);
        }

        this.RefreshConversationList();
    }

    private void OnOmnichannelLabelsOrFiltersChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null && room.Section == WorkspaceSection.Omnichannel)
        {
            this.Room.QuickLabels.Rebuild(room);
        }

        this.RefreshConversationList();
    }

    private void OnSessionLabelsChanged(IReadOnlyList<ConversationLabelItem> labels)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ConversationList.Labels.ApplyLabels(labels);
            }
        });

    private void OnSessionRoomsSynced(IReadOnlyList<ConversationRoomItem> fresh)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            IReadOnlyList<(ConversationRoomItem? Before, ConversationRoomItem After)> changed = _cache.ApplySyncedRooms(fresh);
            if (changed.Count == 0)
            {
                return;
            }

            this.SyncRoomStrangerFlags();
            for (int i = 0; i < changed.Count; i++)
            {
                (ConversationRoomItem? before, ConversationRoomItem after) = changed[i];
                if (before is not null && after.RoomId == this.Room.ActiveRoomId && _cache.FindRoom(after.RoomId) is { } open)
                {
                    this.Room.ShowRoomChange(before, open);
                    if (before.HighlightAdminMessages != open.HighlightAdminMessages && _cache.HasLoadedMessages(open.RoomId))
                    {
                        this.MessageTimeline.RebuildTimeline(open);
                    }
                }
            }

            this.RefreshConversationList();
        });

    private void OnSessionRoomRemoved(Guid roomId, bool byThisDevice)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.DropRemovedRoom(roomId, byThisDevice);
            }
        });

    // Never opens another room: the member did not choose one, and opening it would mark it read. A leave or delete
    // of this device picks the next room itself, when its reply arrives.
    private void DropRemovedRoom(Guid roomId, bool byThisDevice)
    {
        // A reload may have dropped the room already, so only the open room decides.
        if (this.Room.ActiveRoomId != roomId)
        {
            _cache.RemoveRoom(roomId);
            this.MessageComposer.ForgetRoom(roomId);
            this.RefreshConversationList();
            return;
        }

        bool onScreen = this.IsSectionOnScreen(WorkspaceSection.InternalChat);
        this.MessageComposer.LeaveActiveRoom();
        _cache.RemoveRoom(roomId);
        this.MessageComposer.ForgetRoom(roomId);
        this.CloseActiveRoom(closeDetails: !byThisDevice);
        this.RefreshConversationList();
        if (onScreen && !byThisDevice)
        {
            this.RemovedRoomNotice.Show();
        }
    }

    // Leaves no room selected and nothing of the closed one on screen.
    private void CloseActiveRoom(bool closeDetails)
    {
        if (closeDetails)
        {
            this.Navigation.IsMobileDetailsOpen = false;
            this.Navigation.IsDetailsPaneOpen = false;
        }

        this.Navigation.IsMobileConversationOpen = false;
        _cache.SetActiveMembers([]);
        this.Room.Clear();
        this.MessageTimeline.History.SetRoom(null);
        this.MessageTimeline.SharedMedia.Rebuild(Guid.Empty);
        this.MessageTimeline.InChatSearch.Reset();
        this.MessageTimeline.TimelineEntries.Clear();
        this.MessageComposer.Autocomplete.ChannelMentionPicker.SetConversation(Guid.Empty);
    }

    private void OnSessionOrganizationAdminChanged(bool isOrganizationAdmin)
    {
        _ = isOrganizationAdmin;
        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.Room.RoomActions.SharingBlocked.Refresh();
            }
        });
    }

    private void OnSessionOmnichannelLabelsChanged(IReadOnlyList<ConversationLabelItem> labels)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ConversationList.OmnichannelLabels.ApplyLabels(labels);
            }
        });

    private void OnLocaleChanged()
    {
        this.ConversationList.Labels.NotifyLocaleChanged();
        this.ConversationList.OmnichannelLabels.NotifyLocaleChanged();
        this.Contacts.RebuildViews();
        this.Room.NotifyLocaleChanged();
        this.MessageComposer.NotifyLocaleChanged();
        this.MessageTimeline.NotifyLocaleChanged();

        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        this.CustomerInfo.OmnichannelAssignment.RefreshLocalizedText();
        this.Room.GroupParticipants.RefreshLocalizedText();
        this.MessageTimeline.History.RefreshLocalizedText();
        this.MessageComposer.Autocomplete.ChannelMentionPicker.RefreshLocalizedText();

        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null)
        {
            this.Room.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);
            this.MessageTimeline.RebuildTimeline(room);
        }
    }

    private byte[]? TryGetAvatar(Guid objectId)
        => _avatars.TryGet(objectId, out byte[]? bytes) ? bytes : null;

    private void RequestAvatar(Guid objectId, Action<byte[]> onReady)
        => _avatars.Request(objectId, onReady);

    private RateLimitBannerViewModel? _rateLimit;

    /// <summary>Gets the rate-limit notice child view model.</summary>
    public RateLimitBannerViewModel RateLimit => _rateLimit ??= new(_session, _dispatcher, _time);

    private ActionNotice? _actionBanner;

    /// <summary>
    /// The failure of an action that has no place of its own on screen, or whose place was left before the answer came.
    /// </summary>
    public ActionNotice ActionBanner => _actionBanner ??= new(_loc);

    private void ForwardLateNotices()
    {
        ActionNotice[] notices =
        [
            this.Room.RoomActions.Notice,
            this.Room.RoomMembers.Notice,
            this.Room.AddMembersModal.Notice,
            this.Room.Board.Notice,
            this.Room.QuickLabels.Notice,
            this.Room.Relationship.Notice,
            this.MessageComposer.QuickBoardModal.Notice,
            this.NewDirectChatModal.Notice,
            this.ConversationList.Notice,
            this.ConversationList.Labels.FormNotice,
            this.ConversationList.Labels.ListNotice,
            this.ConversationList.OmnichannelLabels.FormNotice,
            this.ConversationList.OmnichannelLabels.ListNotice,
            this.MessageTimeline.MessageActions.Attempt,
            this.CustomerInfo.OmnichannelMerge.Attempt,
        ];
        foreach (ActionNotice notice in notices)
        {
            notice.Late += this.ActionBanner.Show;
        }
    }

    private RemovedRoomNoticeViewModel? _removedRoomNotice;

    /// <summary>Gets the notice shown when the open room was taken away.</summary>
    public RemovedRoomNoticeViewModel RemovedRoomNotice => _removedRoomNotice ??= new(_time);

    private void AttachSessionEvents() { this.AttachConnection(); _ = this.RateLimit; }

    private void ReleaseSessionSubscriptions()
    {
        _connection?.ConnectionStateChanged -= this.OnConnectionStateChanged;
        _rateLimit?.Dispose();
        _removedRoomNotice?.Dispose();
    }
    private void ApplyOverseeRooms(IReadOnlyList<ConversationRoomItem> rooms) { foreach (ConversationRoomItem r in rooms) { _cache.UpsertRoom(r); } this.RefreshConversationList(); }

    /// <summary>True exactly while the session is restoring or re-establishing its connection.</summary>
    [ObservableProperty]
    public partial bool IsReconnecting { get; set; }

    /// <summary>True when the session has no connection capability or its state is connected.</summary>
    private bool IsSessionOnline
        => _connection is null || _connection.ConnectionState == WorkspaceConnectionState.Connected;

    private void AttachConnection()
    {
        if (_session is not ISessionConnectionWorkspaceSession connection)
        {
            return;
        }

        _connection = connection;
        connection.ConnectionStateChanged += this.OnConnectionStateChanged;
        this.IsReconnecting = connection.ConnectionState == WorkspaceConnectionState.Reconnecting;
    }

    private void DetachConnection() => this.ReleaseSessionSubscriptions();

    private void OnConnectionStateChanged(WorkspaceConnectionState state)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.IsReconnecting = state == WorkspaceConnectionState.Reconnecting;
            if (state == WorkspaceConnectionState.Connected)
            {
                _ = this.ResyncAfterReconnectAsync();
                return;
            }

            _connectionDroppedDuringResync = _resyncRunning == 1;
            _listLoads.Abandon();
        });

    private async Task ResyncAfterReconnectAsync()
    {
        if (Interlocked.Exchange(ref _resyncRunning, 1) == 1)
        {
            return;
        }

        try
        {
            // A restore that came while the resync of the dropped connection was still ending is run afterwards.
            do
            {
                _connectionDroppedDuringResync = false;
                await this.LoadNetworkWorkspaceAsync(true, CancellationToken.None).ConfigureAwait(true);
            }
            while (_connectionDroppedDuringResync && !_disposed && this.IsSessionOnline);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed resync keeps the data already shown; the next reconnect tries again.
        }
        finally
        {
            _ = Interlocked.Exchange(ref _resyncRunning, 0);
        }
    }

    /// <summary>Pending incoming friend requests + group invitations count for the left rail badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingContactsBadge))]
    public partial int PendingContactsBadgeCount { get; set; }

    /// <summary>True when there are pending friend requests or group invitations.</summary>
    public bool HasPendingContactsBadge => this.PendingContactsBadgeCount > 0;

    /// <summary>Updates whether non-friend colleagues may send direct messages to the signed-in user.</summary>
    public Task<OpStatus> SetAllowStrangerMessagesPreferenceAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _session.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    /// <summary>Activates the <c>Strangers</c> filter pill in the Internal Chat sidebar.</summary>
    [RelayCommand]
    private async Task OpenStrangersFilterAsync()
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = true;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();

        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Clears the <c>Strangers</c> filter pill and returns to the regular conversation list.</summary>
    [RelayCommand]
    private async Task ClearStrangersFilterAsync()
    {
        if (!this.ConversationList.IsStrangersFilterActive)
        {
            return;
        }

        this.ConversationList.IsStrangersFilterActive = false;
        this.RefreshConversationList();

        if (this.ConversationList.Conversations.Count > 0
            && (this.Room.ActiveRoomId == Guid.Empty || this.ConversationList.FindConversationItem(this.Room.ActiveRoomId) is null))
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    private void OnContactsSnapshotApplied()
    {
        this.PendingContactsBadgeCount = this.Contacts.PendingTotalCount;
        this.SyncRoomStrangerFlags();
        this.ConversationList.MarkContactsInputsApplied();
        this.RefreshConversationList();
        this.Room.Relationship.Refresh();
        this.NewDirectChatModal.Refresh();
    }

    private void SyncRoomStrangerFlags()
    {
        List<ConversationRoomItem> rooms = [.. _cache.Rooms];
        bool changed = false;
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.Section == WorkspaceSection.InternalChat
                && r.Kind == ConversationKind.Direct
                && r.PeerMemberId != Guid.Empty)
            {
                bool isStranger = !this.Contacts.IsFriend(r.PeerMemberId);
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

    private async Task OpenGroupFromContactsAsync(Guid roomId)
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = false;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(roomId).ConfigureAwait(true);
    }

    private async Task LeaveGroupFromContactsAsync(Guid roomId)
    {
        if (await this.ActionBanner.RunAsync(() => _session.LeaveRoomAsync(roomId)).ConfigureAwait(true))
        {
            _cache.RemoveRoom(roomId);
            this.MessageComposer.ForgetRoom(roomId);
            this.RefreshConversationList();
        }
    }

    private void OnSessionContactsChanged()
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _ = this.ReloadRoomsAndContactsFromPushAsync();
            }
        });

    private async Task ReloadRoomsAndContactsFromPushAsync()
    {
        _ = await this.ReloadRoomListAsync(CancellationToken.None).ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        await this.Contacts.RefreshAsync().ConfigureAwait(true);
        await this.StrangerMessages.LoadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task OpenMutualGroupAsync(Guid roomId)
    {
        if (roomId != Guid.Empty)
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
    }

    private void ApplyRoomManagementSaved(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        if (updated.RoomId == this.Room.ActiveRoomId)
        {
            this.MessageTimeline.RebuildTimeline(updated);
        }
    }

    private void ApplyRoomHistoryCleared(ConversationRoomItem room)
    {
        _cache.DropKept(room.RoomId);
        _cache.SetRoomMessages(room.RoomId, []);
        this.MessageTimeline.WithdrawPhotos(room.RoomId);
        this.MessageTimeline.RebuildTimeline(room);
        this.MessageTimeline.SharedMedia.Rebuild(room.RoomId);
    }

    private async Task RemoveActiveRoomFromListAsync(Guid roomId)
    {
        _cache.RemoveRoom(roomId);
        this.MessageComposer.ForgetRoom(roomId);
        this.RefreshConversationList();
        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
        else
        {
            this.CloseActiveRoom(closeDetails: true);
        }
    }

    /// <summary>Toggles the right-hand contextual details drawer or pushes full-screen Info on mobile.</summary>
    [RelayCommand]
    private void ToggleDetailsPane()
    {
        if (this.Navigation.IsCompactLayout)
        {
            this.MessageComposer.Panels.CloseAll();
            this.Room.DetailsDrawer.SubPane = DetailsSubPane.Overview;
            this.Navigation.IsMobileDetailsOpen = !this.Navigation.IsMobileDetailsOpen;
            return;
        }

        this.Navigation.IsDetailsPaneOpen = !this.Navigation.IsDetailsPaneOpen;
    }

    /// <summary>Navigates back to the conversation list on narrow/mobile layouts.</summary>
    [RelayCommand]
    private void BackToConversationList()
    {
        this.Navigation.IsMobileDetailsOpen = false;
        this.MessageComposer.Panels.CloseAll();
        this.Navigation.IsMobileConversationOpen = false;

        this.ConversationList.ClearSelection();
    }

    private async Task OpenCreatedGroupAsync(ConversationRoomItem created, CancellationToken ct)
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(created.RoomId, ct).ConfigureAwait(true);
    }

    /// <summary>Opens or creates a 1-1 direct conversation with <paramref name="peerMemberId"/>.</summary>
    /// <exception cref="Exception">The server did not open the conversation.</exception>
    public async Task OpenDirectConversationWithMemberAsync(Guid peerMemberId)
    {
        if (!await this.StartDirectChatAsync(peerMemberId).ConfigureAwait(true))
        {
            throw new RefusedException("The direct conversation was not opened.");
        }
    }

    private async Task<bool> StartDirectChatAsync(Guid peerMemberId, Func<bool>? stillWanted = null)
    {
        ConversationRoomItem? room = await _session.OpenDirectConversationAsync(peerMemberId).ConfigureAwait(true);
        if (room is null)
        {
            return false;
        }

        bool isStranger = room.PeerMemberId != Guid.Empty && !this.Contacts.IsFriend(room.PeerMemberId);
        room = room with { IsStranger = isStranger };

        if (_cache.FindRoom(room.RoomId) is null)
        {
            _cache.InsertRoom(0, room);
        }

        // The dialog that asked was closed meanwhile: the chat joins the list and nobody is moved.
        if (stillWanted?.Invoke() == false)
        {
            this.RefreshConversationList();
            return true;
        }

        this.NewDirectChatModal.IsOpen = false;
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = isStranger;
        this.ConversationList.Labels.ClearFiltersCommand.Execute(null);
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
        return true;
    }

    private void OnSessionOmnichannelConversationChanged(ConversationRoomItem room)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.CustomerInfo.NoteConversationPush(room.RoomId);
            _cache.UpsertRoom(room);
            this.RefreshConversationList();
            if (room.RoomId == this.Room.ActiveRoomId)
            {
                this.Room.ApplyMarkers(room);
                if (!this.CustomerInfo.IsEditingCustomerInfo)
                {
                    this.Room.ActiveRoomTitle = room.Title;
                    this.Room.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
                    this.CustomerInfo.DetailsCustomerHandle = room.CustomerHandle;
                }

                this.CustomerInfo.OmnichannelAssignment.Apply(room);
            }
        });

    private void OnSessionChannelAccountNoticesChanged(IReadOnlyList<ChannelAccountNoticeItem> notices)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.CustomerInfo.ApplyChannelAccountNotices(notices);
            }
        });

    private void OnSessionQuickRepliesChanged(IReadOnlyList<QuickReplyTemplate> replies)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.MessageComposer.ApplyUpdatedQuickReplies(replies);
            }
        });

    private void OnSessionOmnichannelPermissionsChanged(OmnichannelPermissionSet permissions)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.CustomerInfo.ApplyOmnichannelPermissions(permissions);
            }
        });

    [RelayCommand]
    private async Task HeaderEditOrProfileAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (this.Room.IsOmnichannelRoom)
        {
            this.CustomerInfo.BeginEditCustomerInfo();
            return;
        }

        if (!this.Room.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            await this.Room.OpenMemberProfileAsync(room.PeerMemberId).ConfigureAwait(true);
            return;
        }

        if (this.Room.CanEditActiveRoomInfo)
        {
            this.Room.EditRoomProfileModal.Open(room, this.Room.ActiveRoomAvatarBytes, this.Room.ActiveRoomInitials, this.Room.ActiveRoomColorIndex);
        }
    }

    [RelayCommand]
    private Task CreateGroupWithPeerAsync()
    {
        Guid? peer = _cache.FindRoom(this.Room.ActiveRoomId) is { PeerMemberId: Guid peerId } && peerId != Guid.Empty ? peerId : null;
        return this.CreateGroupModal.OpenWithPreselectedAsync(peer, CancellationToken.None);
    }

    /// <summary>Audited read-only oversee entry (inert unless the account holds the permission).</summary>
    public OverseeViewModel Oversee => field ??= new(_session, _loc, this.ApplyOverseeRooms, id => this.SelectRoomAsync(id), this.ActionBanner);

    /// <summary>Switches between Internal Chat, Omnichannel Inbox, Contacts, and Mobile Me sections.</summary>
    [RelayCommand]
    private async Task SwitchSectionAsync(WorkspaceSection section)
    {
        if (this.Navigation.ActiveSection == section)
        {
            if (this.Navigation.IsCompactLayout && section is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel)
            {
                this.BackToConversationList();
            }

            return;
        }

        this.Navigation.IsMobileDetailsOpen = false;
        this.MessageComposer.Panels.CloseAll();
        this.Navigation.IsMobileConversationOpen = false;

        this.Navigation.ActiveSection = section;
        if (section == WorkspaceSection.PersonalMe)
        {
            return;
        }

        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = false;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        this.ConversationList.MessageSearch.SetQuery(this.ConversationList.SearchQuery);

        if (section == WorkspaceSection.Contacts)
        {
            await this.Contacts.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (this.Navigation.IsCompactLayout)
        {
            this.ConversationList.ClearSelection();

            return;
        }

        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Opens a row of the customer channels card; on compact layouts the chat replaces the details screen.</summary>
    private Task OpenCustomerChannelAsync(Guid roomId)
    {
        this.Navigation.IsMobileDetailsOpen = false;
        return this.SelectRoomFromUIAsync(roomId);
    }

    private async Task SelectRoomFromUIAsync(Guid roomId)
    {
        try
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during room teardown.
        }
    }

    private void OnSessionMemberNamesChanged()
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.ApplyNamesToOpenMembers();
            IReadOnlyList<Guid> changed = _cache.ApplyMemberNames();
            if (changed.Count == 0)
            {
                return;
            }

            if (_cache.FindRoom(this.Room.ActiveRoomId) is { } open && changed.Contains(open.RoomId))
            {
                this.MessageTimeline.RebuildTimeline(open);
                this.MessageTimeline.SharedMedia.Rebuild(open.RoomId);
                this.MessageComposer.RefreshQuoteAuthor();
            }

            this.RefreshConversationList();
        });

    // The member list that is open follows an erasure.
    private void ApplyNamesToOpenMembers()
    {
        if (_memberName is not { } name)
        {
            return;
        }

        IReadOnlyList<ConversationMemberItem> held = _cache.ActiveMembers;
        ConversationMemberItem[] named = [.. held.Select(name)];
        if (named.Where((member, i) => !ReferenceEquals(member, held[i])).Any())
        {
            _cache.SetActiveMembers(named);
            this.Room.RoomMembers.Rebuild(named, this.Room.CanManageActiveRoom);
        }
    }

    private void OnSessionMessageReceived(ChatMessageItem message)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.MessageTimeline.AppendOrReplaceMessage(message.RoomId, message);
            }
        });

    private void OnSessionRoomReadStateUpdated(Guid roomId, long lastReadSeq, int mentionCount)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.MessageTimeline.UpdateRoomReadStateLocal(roomId, lastReadSeq, mentionCount);
            }
        });
}

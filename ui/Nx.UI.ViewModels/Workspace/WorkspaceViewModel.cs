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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Connection;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace.Loading;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Refresh;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Nx.UI.ViewModels.Workspace.Sections;
using Nx.UI.ViewModels.Workspace.SessionEvents;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;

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
    private readonly WorkspacePreferenceState _preferences = new();
    private readonly AvatarBytesHydrator _avatars;
    private readonly WorkspaceConnection _connection;
    private readonly ConversationLabelManagerViewModel _labels;
    private readonly ConversationLabelManagerViewModel _omnichannelLabels;
    private readonly RoomMuteCoordinator _muteCoordinator;
    private readonly RoomDraftStore _draftStore = new();
    private readonly OmnichannelActions _omnichannel;
    private bool _disposed;
    private readonly RoomCloser _closer;
    private readonly RoomOpener _opener;
    private readonly RoomListReloader _roomList;
    private readonly WorkspaceLoader _loader;
    private readonly ContactConversations _contactConversations;
    private readonly CustomerSection _customerSection;
    private readonly CustomerListMarks _customerMarks;
    private readonly IDisposable _dueTasks;
    private readonly RoomSessionEvents _roomEvents;
    private readonly OmnichannelSessionEvents _omnichannelEvents;
    private readonly CatalogSessionEvents _catalogEvents;
    private readonly CustomerAccessSessionEvents _customerAccessEvents;
    private readonly SectionSwitcher _sections;
    private bool _couldReadCustomerConversations;
    private readonly WorkspaceRefresher _refresher;

    /// <summary>Initializes a new <see cref="WorkspaceViewModel"/>.</summary>
    public WorkspaceViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        IFilePickerService filePickerService,
        TimeProvider? time = null,
        Action? onBadgeCountsChanged = null,
        Func<Task<string?>>? clipboardTextProvider = null,
        Action<ArrivedMessage>? onIncomingNotificationCandidate = null,
        Func<Guid, Task>? onOpenMemberProfile = null,
        Func<string, Task>? clipboardTextWriter = null,
        Func<Task<IReadOnlyList<PickedMediaFile>>>? clipboardMediaProvider = null,
        Func<bool, Task>? captureScreenRequested = null,
        Func<byte[], Task>? clipboardImageWriter = null,
        IVideoPlaybackService? videoPlayback = null,
        Action<Guid, string>? onDueReminderCandidate = null,
        Action<Guid, Guid, string, string>? onDueTaskCandidate = null,
        PictureBudget? pictures = null)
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
        this.RemovedRoomNotice = new(_time);
        this.RateLimit = new(_time);
        this.StrangerMessages = new StrangerMessagesSetting(_session.Contacts);
        _muteCoordinator = new RoomMuteCoordinator(_session.RoomPreferences, _cache.RoomList, _time, _dispatcher.Post, () => _refresher!.OnRoomPreferencesApplied());

        _cache.Held += kept => _ = _session.SaveKeptMessageAsync(kept, CancellationToken.None);
        _cache.Released += kept => _ = _session.RemoveKeptMessageAsync(kept.Message.RoomId, kept.Message.ClientMessageId, CancellationToken.None);
        _cache.Time = _time;
        _cache.Name = _session.WithMemberName;
        _cache.RoomList.Name = _session.WithMemberName;

        _labels = new(
            _session.Labels,
            _loc,
            () => _refresher!.GetRoomsForSection(WorkspaceSection.InternalChat),
            () => _refresher!.OnPersonalLabelsOrFiltersChanged());
        _omnichannelLabels = new(
            _session.Tags,
            _loc,
            () => _refresher!.GetRoomsForSection(WorkspaceSection.Omnichannel),
            () =>
            {
                this.ConversationList?.Inbox.OnTagsChanged();
                _refresher!.OnOmnichannelLabelsOrFiltersChanged();
            },
            isOrganizationScoped: true,
            saveFailureText: this.OmnichannelTagErrorFor);
        _avatars = new AvatarBytesHydrator(_session.Objects, _dispatcher);
        this.Contacts = new ContactsViewModel(
            _session.Contacts,
            _loc,
            _time,
            _dispatcher.Post,
            () => _cache.Rooms,
            () => [.. _labels.Items.Select(static option => new ConversationLabelItem
            {
                LabelId = option.LabelId,
                Name = option.Name,
                ColorIndex = (byte)option.ColorIndex,
                SortOrder = option.SortOrder,
                RoomIds = option.RoomIds,
            })],
            peerMemberId => this.ActionBanner.RunAsync(
                async () => await _contactConversations!.StartDirectAsync(peerMemberId).ConfigureAwait(true) ? OpStatus.Ok : OpStatus.Fault),
            id => _onOpenMemberProfile is null ? Task.CompletedTask : _onOpenMemberProfile(id),
            roomId => _contactConversations!.OpenGroupAsync(roomId),
            roomId => _contactConversations!.LeaveGroupAsync(roomId),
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
            () => _omnichannel!,
            onOpenMemberProfile);
        _omnichannel = new OmnichannelActions(_session, _loc, this.Navigation, this.Room);
        _omnichannelLabels.CanManage = _omnichannel.Permissions.CanAssign;
        this.CustomerInfo = new CustomerInfoViewModel(
            _session,
            _cache,
            _loc,
            _time,
            this.Navigation,
            this.Room,
            clipboardTextWriter,
            this.ActionBanner,
            _omnichannel);
        this.CustomerInfo.ListInvalidated += this.RefreshConversationList;
        this.Room.AddChannelMembersRequested += this.CustomerInfo.ChannelGroupHubDialog.OpenForAddMembers;
        this.MessageTimeline = new MessageTimelineViewModel(
            _session,
            _cache,
            _dispatcher,
            _loc,
            _time,
            this.Navigation,
            this.Room,
            _preferences,
            _omnichannel,
            _labels,
            new AttachmentActions(_session, _cache.SideSets, this.Room, _filePickerService, videoPlayback, _loc, this.ActionBanner, _cache.HasEnded),
            clipboardTextWriter,
            clipboardImageWriter,
            onOpenMemberProfile,
            onIncomingNotificationCandidate,
            id => this.SelectRoomAsync(id),
            url => this.OpenExternalUriRequested?.Invoke(url),
            this.ActionBanner,
            onDueReminderCandidate,
            pictures ?? new PictureBudget());
        this.MessageTimeline.ListInvalidated += this.RefreshConversationList;
        SidebarMessageSearchViewModel messageSearch = new(_session, _loc, _time, new MessageJumpCoordinator(this.Room, id => this.SelectRoomAsync(id), this.MessageTimeline.TryJumpToMessage, this.MessageTimeline.Intake.LoadMessageWindowAsync) { BeginJump = this.MessageTimeline.BeginJump, WatchJump = this.MessageTimeline.WatchJump, Shown = () => { if (this.Navigation.IsCompactLayout) { this.Navigation.IsMobileConversationOpen = true; } } }, _cache.FindRoom, () => this.Navigation.ActiveSection, _cache.RemovedFileOf);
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
            _dispatcher,
            _omnichannel,
            _labels,
            _omnichannelLabels,
            messageSearch);
        CustomerStageCatalog stageCatalog = new(_session.CustomerCareClient, _dispatcher);
        stageCatalog.Changed += this.ReadRowsOnArchivedStep;
        _customerMarks = new CustomerListMarks(stageCatalog, _loc, _time, _dispatcher.Post, () => this.ConversationList.Conversations, _cache.FindRoom);
        this.ConversationList.CustomerMarks = _customerMarks;
        CustomerWrites customerWrites = new();
        CustomerCareViewModel customerCare = new(
            _session,
            _dispatcher,
            _loc,
            _time,
            this.Room,
            stageCatalog,
            () => _omnichannel.Permissions,
            customerWrites);
        CustomerRecordViewModel record = new(
            this.Navigation,
            _loc,
            this.OpenBehindRecordAsync,
            this.OpenCustomerConversationAsync,
            () =>
            {
                // The record shows the whole card, also when it was folded beside a conversation.
                this.Room.DetailsDrawer.IsCareExpanded = true;
                customerCare.Follow();
            },
            () => this.Room.ActiveRoomId);
        this.Room.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
            {
                record.ShowReady();
            }
        };
        customerCare.RecordCustomer = () => record.Shown;
        customerCare.PreferredPipeline = () => _customerSection?.Customers.Chooser.Chosen ?? Guid.Empty;
        _customerSection = new CustomerSection(
            _session,
            _dispatcher,
            _loc,
            _time,
            this.Navigation,
            () => _omnichannel.Permissions,
            _cache.FindRoom,
            this.RequestAvatar,
            this.ActionBanner.Show,
            stageCatalog,
            customerCare,
            record,
            customerWrites);
        _dueTasks = _session.CustomerCareClient.SubscribeTaskDue(task => _dispatcher.Post(() => this.OnTaskDue(task, onDueTaskCandidate)));
        this.ConversationList.ConversationPicked += roomId =>
        {
            _wishes++;
            // A filtered row may be a conversation the list does not hold.
            if (_cache.FindRoom(roomId) is null && this.ConversationList.Inbox.Find(roomId) is not null)
            {
                _ = this.OpenCustomerConversationAsync(roomId);
            }
            else
            {
                _sections!.OnConversationPicked(roomId);
            }
        };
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
            _omnichannel,
            _filePickerService,
            clipboardTextProvider,
            clipboardMediaProvider,
            captureScreenRequested);
        this.MessageComposer.MessageSent += this.MessageTimeline.Intake.AppendOrReplaceMessage;
        this.MessageComposer.SendCompleted += this.MessageTimeline.RequestScrollToBottom;
        this.MessageComposer.ListInvalidated += this.RefreshConversationList;
        this.MessageComposer.DialogSendRefused += this.ActionBanner.Show;
        this.MessageTimeline.QuoteReplyRequested += this.MessageComposer.StartQuoteReply;
        this.MessageComposer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MessageComposerViewModel.IsInternalNoteMode))
            {
                this.MessageTimeline.FollowNoteMode(this.MessageComposer.IsInternalNoteMode);
            }
        };
        this.MessageTimeline.RowsBuilt += this.MessageComposer.RefreshQuoteAuthor;
        this.MessageTimeline.RowsBuilt += this.CustomerInfo.NotifyFriendInviteCards;
        this.MessageTimeline.CustomerDetailsRequested += this.ShowCustomerDetails;
        this.MessageTimeline.MessagesEnded += this.MessageComposer.BlankQuote;
        this.MessageTimeline.MessagesEnded += (_, ended) => messageSearch.Remove(new MessageRemoval(Guid.Empty, ended));
        this.MessageTimeline.MessagesRemoved += messageSearch.Remove;
        this.MessageTimeline.FilesRemoved += this.MessageComposer.BlankRemovedQuotes;
        this.MessageTimeline.FilesRemoved += (_, rows) => messageSearch.ApplyRemovedFiles(rows);
        _cache.RoomList.Gone += roomId => this.MessageTimeline.RemoveFromSearches(new MessageRemoval(roomId, new HashSet<Guid>(), IsWholeRoom: true));
        this.Room.HistoryCleared += room => this.MessageTimeline.RemoveFromSearches(new MessageRemoval(room.RoomId, new HashSet<Guid>(), room.LastSeq));
        this.CustomerInfo.RoomUpdated += updated => _refresher!.UpdateCachedRoom(updated);
        // From a record, another channel of the customer is written to in the inbox.
        this.CustomerInfo.ChannelOpened += roomId => this.Navigation.IsCrmSection
            ? this.ShowAndSelectRoomAsync(roomId)
            : _sections!.OpenCustomerChannelAsync(roomId);
        this.CustomerInfo.DuplicateOpened += duplicate => duplicate.RoomId == Guid.Empty
            ? this.ShowCustomerRecordAsync(duplicate.ContactId, duplicate.Name)
            : this.OpenCustomerConversationAsync(duplicate.RoomId);
        _couldReadCustomerConversations = this.CanReadCustomerConversations;
        // The order in which a change of rights reaches the parts; the loader and the cards are added further down.
        _omnichannel.RightsChanged += this.CustomerInfo.NotifyRights;
        _omnichannel.RightsChanged += () => _refresher!.OnOmnichannelPermissionsApplied();
        _omnichannel.RightsChanged += () =>
        {
            bool lostReading = _couldReadCustomerConversations && !this.CanReadCustomerConversations;
            _couldReadCustomerConversations = this.CanReadCustomerConversations;
            this.OnPropertyChanged(nameof(this.CanReadCustomerConversations));
            _customerSection.PermissionsChanged();
            this.ConversationList.Inbox.OnPermissionsChanged();

            // A phone has no tab left for the inbox it stands on either.
            bool wasReading = lostReading && this.Navigation is { IsCompactLayout: true, IsOmnichannelSection: true, IsMobileConversationOpen: true };
            if (lostReading)
            {
                this.LeaveInboxWithoutItsTab();
            }

            // Without the right the section is not there, so it is left.
            if (this.Navigation.IsCrmSection && !this.Customers.IsAvailable)
            {
                _ = _sections!.SwitchAsync(WorkspaceSection.InternalChat);
            }

            // Left before it is removed, the conversation would go without a word.
            if (wasReading)
            {
                this.RemovedRoomNotice.Show();
            }
        };
        this.CustomerInfo.AccountNoticesChanged += this.Room.NotifyMarkerRightsChanged;
        this.Room.ListInvalidated += this.RefreshConversationList;
        this.Room.RoomUpdated += updated => _refresher!.UpdateCachedRoom(updated);
        this.Room.ManagementSaved += updated => _refresher!.ApplyRoomManagementSaved(updated);
        this.Room.HistoryCleared += room => _refresher!.ApplyRoomHistoryCleared(room);
        this.Room.RoomLeft += this.RemoveActiveRoomFromListAsync;
        this.CreateGroupDialog = new CreateGroupDialogViewModel(_session, _loc, () => this.Account.MemberId, ct => _filePickerService.PickImageAsync(ct), created => _cache.InsertRoom(0, created), (created, ct) => _contactConversations!.OpenCreatedGroupAsync(created, ct), _ => _loader!.ReloadFromPushAsync(), _time);
        this.BrowseGroupsDialog = new BrowseGroupsDialogViewModel(_session.RoomDirectory, _loc, _ => _loader!.ReloadFromPushAsync(), this.OpenBrowsedGroupAsync, _time);
        this.NewDirectChatDialog = new NewDirectChatDialogViewModel(_session, _loc, () => this.Account, (id, stillWanted) => _contactConversations!.StartDirectAsync(id, stillWanted), id => this.Contacts.GetRelationship(id), (id, greeting) => this.Room.Relationship.SendFriendRequestToPeerAsync(this.NewDirectChatDialog!.Notice, id, greeting, "directory"), () => this.Contacts.RefreshAsync(), _time);
        this.ForwardLateNotices();
        _closer = new RoomCloser(_cache, this.Navigation, this.Room, this.MessageTimeline, this.MessageComposer, this.ConversationList, this.RemovedRoomNotice, this.CustomerInfo);
        _opener = new RoomOpener(_session, _cache, this.Navigation, this.Room, this.MessageTimeline, this.MessageComposer, this.CustomerInfo, this.ConversationList);
        _roomList = new RoomListReloader(_session, _cache, this.Room, this.MessageTimeline);
        _roomList.Reloaded += this.ForgetOverseeListing;
        _loader = new WorkspaceLoader(
            _session,
            _cache,
            _loc,
            _preferences,
            _draftStore,
            _roomList,
            _opener,
            _closer,
            this.Room,
            this.MessageTimeline,
            this.MessageComposer,
            this.CustomerInfo,
            _omnichannel,
            this.ConversationList,
            this.Contacts,
            () => _connection!.IsOnline,
            this.StrangerMessages.LoadAsync);
        _omnichannel.RightsChanged += this.CustomerInfo.NotifyCardRights;
        _contactConversations = new ContactConversations(
            _session.RoomDirectory,
            _cache,
            this.Navigation,
            this.Contacts,
            this.ConversationList,
            _opener,
            _closer,
            this.Room.RoomActions,
            () => this.NewDirectChatDialog.IsOpen = false);
        this.WireDangerConfirmation();
        this.WireOversee();
        _roomEvents = new RoomSessionEvents(_session, _dispatcher, _cache, this.Room, this.MessageTimeline, this.MessageComposer, this.ConversationList, _closer, _contactConversations);
        _omnichannelEvents = new OmnichannelSessionEvents(_session, _dispatcher, _cache, this.Room, this.CustomerInfo, this.ConversationList, _closer, _opener, this.MessageTimeline.InvalidateListOncePerPass,
            this.ConversationList.Inbox.OnConversationPushed,
            roomId =>
            {
                _customerSection.ConversationGone(roomId);
                this.ConversationList.Inbox.OnConversationGone(roomId);
            });
        _catalogEvents = new CatalogSessionEvents(_session, _dispatcher, this.ConversationList, this.MessageComposer, this.CustomerInfo, _omnichannel, _loader.ReloadFromPushAsync);
        _customerAccessEvents = new CustomerAccessSessionEvents(_session, _dispatcher, _cache, this.Room, this.MessageTimeline, this.ConversationList, this.CustomerInfo, _closer, _loader.LoadCustomerConversationsAsync, withheld =>
        {
            _customerSection.AccessChanged(withheld);
            if (withheld)
            {
                this.ConversationList.Inbox.Close();
            }
        });
        _sections = new SectionSwitcher(_dispatcher, this.Navigation, this.Room, this.MessageComposer, this.ConversationList, this.Contacts, _opener, _cache, _closer);
        _refresher = new WorkspaceRefresher(_cache, _loc, this.Room, this.MessageTimeline, this.MessageComposer, this.CustomerInfo, _omnichannel, this.ConversationList, this.Contacts);
        _loc.LocaleChanged += this.OnServerKeyLocaleChanged;
        _connection = new WorkspaceConnection(
            _session,
            _dispatcher,
            state =>
            {
                this.IsReconnecting = state == WorkspaceConnectionState.Reconnecting;
                this.IsServerKeyChanged = state == WorkspaceConnectionState.ServerKeyChanged;
            },
            () =>
            {
                _roomList.Abandon();
                this.MessageTimeline.ShowPollsOffline();
                _customerSection.Disconnected();
            },
            ct =>
            {
                this.MessageTimeline.RetryFailedMedia();
                _customerSection.Reconnected();
                this.ConversationList.Inbox.OnReconnected();
                return _loader.LoadNetworkAsync(true, ct);
            });
        _session.RateLimited += this.OnRateLimited;
        _session.OrganizationProfile.OrganizationProfileChanged += this.OnOrganizationProfileChanged;
        this.ApplyOrganizationProfile();
        this.Announcements = new AnnouncementsViewModel(_session.Announcements, _dispatcher, _loc, _time);
        this.DeviceSessions = new DeviceSessionsViewModel(_session.DeviceSessions, _loc, _time);
    }

    /// <summary>Where the shown account is signed in.</summary>
    public DeviceSessionsViewModel DeviceSessions { get; }

    /// <summary>The organization's announcements, as the shown account sees them.</summary>
    public AnnouncementsViewModel Announcements { get; }

    /// <summary>Raised when the View should open an external HTTP/HTTPS/mailto link in the system browser.</summary>
    public event Action<string>? OpenExternalUriRequested;

    /// <summary>Section, compact layout, open mobile screens, details pane and bottom bar.</summary>
    public WorkspaceNavigationViewModel Navigation { get; } = new();

    /// <summary>Gets the notice shown when the open room was taken away.</summary>
    public TransientNoticeViewModel RemovedRoomNotice { get; }

    /// <summary>Gets the notice shown after a call was finally rejected as rate limited.</summary>
    public TransientNoticeViewModel RateLimit { get; }

    /// <summary>The open room.</summary>
    public ActiveRoomViewModel Room { get; }

    /// <summary>The customer behind an omnichannel room and the member's omnichannel rights.</summary>
    public CustomerInfoViewModel CustomerInfo { get; }

    /// <summary>The sales care card of the open customer.</summary>
    public CustomerCareViewModel CustomerCare => _customerSection.CustomerCare;

    /// <summary>The customers in care, the second view of the omnichannel section.</summary>
    public CustomerListViewModel Customers => _customerSection.Customers;

    /// <summary>The book of all customers, the third view of the customers section.</summary>
    public CustomerBookViewModel CustomerBook => _customerSection.CustomerBook;

    /// <summary>Birthday, e-mail and gender in the record of a customer.</summary>
    public CustomerDetailsViewModel RecordDetails => _customerSection.RecordDetails;

    /// <summary>The number on the tab of the customers section.</summary>
    public CustomerDueBadge CustomerDue => _customerSection.CustomerDue;

    /// <summary>The sidebar conversation list.</summary>
    public ConversationListViewModel ConversationList { get; }

    /// <summary>The message timeline of the open room.</summary>
    public MessageTimelineViewModel MessageTimeline { get; }

    /// <summary>The composer of the open room.</summary>
    public MessageComposerViewModel MessageComposer { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>The sheet that holds a list's filters on a phone.</summary>
    public FilterSheetViewModel FilterSheet => field ??= new(this);

    /// <summary>Agent receive status of the signed-in member and the supervisor team view.</summary>
    public AgentAvailabilityViewModel AgentAvailability => field ??= new(_session, _dispatcher, () => _omnichannel.Permissions);

    /// <summary>Create Group dialog: invite-only group with selected colleagues and optional avatar.</summary>
    public CreateGroupDialogViewModel CreateGroupDialog { get; }

    /// <summary>Finds and joins public groups.</summary>
    public BrowseGroupsDialogViewModel BrowseGroupsDialog { get; }

    /// <summary>New 1-1 Direct Chat colleague picker with friend-request actions.</summary>
    public NewDirectChatDialogViewModel NewDirectChatDialog { get; }

    /// <summary>Intra-organization Contacts, Joined Groups, Friend Requests &amp; Group Invitations controller.</summary>
    public ContactsViewModel Contacts { get; }

    /// <summary>"Messages from strangers" of this account.</summary>
    internal StrangerMessagesSetting StrangerMessages { get; }

    /// <summary>Signed-in account and server descriptor for this scope.</summary>
    public ServerAccountDescriptor Account => _session.Account;

    /// <summary>Active workspace session.</summary>
    public IWorkspaceSession Session => _session;

    /// <summary>Whether to apply a subtle tint to the timeline background.</summary>
    [ObservableProperty]
    public partial bool UseConversationTintBackground { get; set; }

    /// <summary>Applies live user preferences from <see cref="Settings.SettingsViewModel"/>.</summary>
    public void ApplyPreferences(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        WorkspacePreferences previous = _preferences.Current;
        WorkspacePreferences next = WorkspacePreferences.From(preferences);
        bool preloadChanged = previous.AutoPreloadMediaOnSync != next.AutoPreloadMediaOnSync;

        this.UseConversationTintBackground = preferences.UseConversationTintBackground;
        CustomerViewChoice customers = preferences.CustomerViewChoices.GetValueOrDefault(this.Account.ScopeKey) ?? new();
        this.Customers.RememberView(customers.Board, customers.Book);
        this.Customers.RememberPipeline(customers.PipelineId, customers.OnePipelineList);
        _preferences.Current = next;

        this.MessageComposer.ApplyPreferences(previous, preferences.SendOnEnter);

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
    public Task InitializeAsync(CancellationToken ct = default) => _loader.InitializeAsync(ct);

    // The two parts of the first load, for the shell to show the stored rooms between them.
    internal Task<bool> LoadStoredAsync(CancellationToken ct = default) => _loader.LoadStoredAsync(ct);

    internal Task LoadServerAsync(bool renderedFromCache, CancellationToken ct = default) => _loader.LoadServerAsync(renderedFromCache, ct);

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
        => _opener.SelectAsync(roomId, false, ct);

    /// <summary>Keeps what the composer holds; ends when the drafts written so far are stored.</summary>
    internal Task StoreDraftAsync() => this.MessageComposer.Drafts.StoreActiveAsync();

    /// <summary>Changes the signed-in member's own password on the active session.</summary>
    public Task<(OpStatus Status, int MinPasswordLength)> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
        => _session.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions, ct);

    /// <summary>The app's lock covers the workspace: what was read of the customers goes, and is read again after it.</summary>
    public void SetCustomerBookLocked(bool locked) => _customerSection.SetLocked(locked);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        this.UnwireDangerConfirmation();
        _session.OrganizationProfile.OrganizationProfileChanged -= this.OnOrganizationProfileChanged;
        this.Announcements.Dispose();
        this.DeviceSessions.Dispose();
        this.Contacts.Close();
        this.BrowseGroupsDialog.CloseCommand.Execute(null);
        // A search still pending or running must not ask the server, or show anything, after sign-out.
        this.ConversationList.MessageSearch.Reset();
        this.MessageTimeline.InChatSearch.Reset();
        _connection.Dispose();
        _roomList.Dispose();
        _opener.Dispose();
        _session.RateLimited -= this.OnRateLimited;
        this.RateLimit.Dispose();
        this.RemovedRoomNotice.Dispose();
        _roomEvents.Dispose();
        _omnichannelEvents.Dispose();
        _catalogEvents.Dispose();
        _customerAccessEvents.Dispose();
        _sections.Dispose();
        _refresher.Dispose();
        _loc.LocaleChanged -= this.OnServerKeyLocaleChanged;
        this.Room.Presence.Dispose();
        this.Room.ReplyWindow.Dispose();
        _muteCoordinator.Dispose();
        this.CustomerInfo.Dispose();
        _omnichannel.Dispose();
        _dueTasks.Dispose();
        await _customerSection.DisposeAsync().ConfigureAwait(true);
        this.ConversationList.Inbox.Dispose();
        _customerMarks.Dispose();
        this.Room.GroupParticipants.Dispose();
        this.Room.ChannelGroup.Dispose();
        this.MessageTimeline.Dispose();
        this.MessageComposer.Dispose();
        await _session.DisposeAsync().ConfigureAwait(true);
    }

    // Archiving a step or a pipeline moves its open deals, and no push says so for each conversation: the list reads
    // them again, once.
    private void ReadRowsOnArchivedStep()
    {
        if (_cache.Rooms.Any(r => _customerSection.Stages.Retired.Contains(r.OpenDealStageId)))
        {
            _ = this.ReadRowsAsync();
        }
    }

    private async Task ReadRowsAsync()
    {
        (bool applied, _) = await _roomList.ReloadAsync(CancellationToken.None).ConfigureAwait(true);
        if (applied)
        {
            this.RefreshConversationList();
        }
    }

    // The panels of a record are those of its conversation, which is opened without being shown.
    private async Task OpenBehindRecordAsync(Guid roomId)
    {
        if (this.Room.ActiveRoomId == roomId)
        {
            return;
        }

        if (_cache.FindRoom(roomId) is null)
        {
            (OpStatus status, ConversationRoomItem? room) = await _session.CustomerConversations.MakeOmnichannelConversationKnownAsync(roomId).ConfigureAwait(true);
            if (_disposed || this.Customers.Record.Shown?.ConversationId != roomId)
            {
                return;
            }

            if (room is null)
            {
                string key = status is OpStatus.NotFound or OpStatus.Forbidden ? nameof(LocalizationService.ConversationGoneNotice) : nameof(LocalizationService.ConversationOpenFailedNotice);
                this.ActionBanner.Show(_loc.Get(key));
                return;
            }

            if (_cache.FindRoom(roomId) is null)
            {
                _cache.UpsertRoom(room);
                this.RefreshConversationList();
            }
        }

        await _opener.SelectAsync(roomId, cacheOnly: false, CancellationToken.None, onScreen: false).ConfigureAwait(true);
        this.CustomerCare.Follow();
    }

    /// <summary>Opens the record of the open conversation's customer in the customers section.</summary>
    [RelayCommand]
    private async Task OpenCustomerRecordAsync()
    {
        if (this.Room.CurrentRoom is not { } room || room.ChannelContactId == Guid.Empty || !this.Customers.IsAvailable)
        {
            return;
        }

        (Guid contact, Guid roomId, string name) = (room.ChannelContactId, room.RoomId, room.Title);
        await _sections.SwitchAsync(WorkspaceSection.Crm).ConfigureAwait(true);
        this.Customers.Record.Open(contact, roomId, name);
    }

    private void RefreshConversationList() => this.ConversationList.RefreshConversationList();

    private void NotifyBadgeCounts() => _onBadgeCountsChanged?.Invoke();

    private void OnConversationListRefreshed()
    {
        this.Oversee.IsOpen = _cache.Rooms.Any(static r => r.IsOverseeReadOnly);

        // Every way a room goes ends here; the viewer of that room closes, whichever room is shown.
        this.MessageTimeline.RefreshPhotoViewer();

        // A phone showing the list has no selected row, or tapping the room left behind would do nothing.
        if (this.Navigation.IsCompactLayout && !this.Navigation.IsMobileConversationOpen)
        {
            this.ConversationList.ClearSelection();
        }

        this.CustomerInfo.CustomerChannels.Refresh();
        this.CustomerCare.Follow();
        _customerMarks.Rearm();
        this.CustomerInfo.NotifyFriendRequestAvailability();
        this.NotifyBadgeCounts();
        _muteCoordinator.Rearm();
    }

    // A task of the member became due; it is told as the customer's, whose conversation a tap opens, or without one their
    // record.
    private void OnTaskDue(CustomerTask task, Action<Guid, Guid, string, string>? tell)
    {
        ConversationRoomItem? room = _cache.FindRoom(task.ConversationId)
            ?? _cache.Rooms.FirstOrDefault(r => r.ChannelContactId == task.ContactId);
        tell?.Invoke(
            room?.RoomId ?? task.ConversationId,
            task.ContactId,
            room?.Title ?? _loc.CareCustomerFallback,
            CustomerCareText.Kind(task.Kind, _loc));
    }

    private string OmnichannelTagErrorFor(OpStatus status) => _omnichannel.OmnichannelErrorFor(status, OmnichannelErrorKind.Tag);

    private byte[]? TryGetAvatar(Guid objectId)
        => _avatars.TryGet(objectId, out byte[]? bytes) ? bytes : null;

    private void RequestAvatar(Guid objectId, Action<byte[]> onReady)
        => _avatars.Request(objectId, onReady);

    private void OnRateLimited() => _dispatcher.Post(this.RateLimit.Show);

    private ActionNotice? _actionBanner;

    /// <summary>
    /// The failure of an action that has no place of its own on screen, or whose place was left before the answer came.
    /// </summary>
    public ActionNotice ActionBanner => _actionBanner ??= new(_loc);

    private void ForwardLateNotices()
    {
        ActionNotice[] notices =
        [
            this.Room.RoomActions.Confirmation.Notice,
            this.Room.RoomMembers.Notice,
            this.Room.AddMembersDialog.Notice,
            this.Room.Board.Notice,
            this.Room.QuickLabels.Notice,
            this.Room.Relationship.Notice,
            this.MessageComposer.QuickBoardDialog.Notice,
            this.NewDirectChatDialog.Notice,
            this.BrowseGroupsDialog.Notice,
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

        // These dialogs have no notice of their own: they say only what comes after they were closed.
        this.CreateGroupDialog.Late += sentence => this.ActionBanner.Keep(this.CreateGroupDialog, sentence);
        this.Room.EditRoomProfileDialog.Late += sentence => this.ActionBanner.Keep(this.Room.EditRoomProfileDialog, sentence);
        this.Room.RoomActions.Disappearing.Late += sentence => this.ActionBanner.Keep(this.Room.RoomActions.Disappearing, sentence);
    }

    /// <summary>True exactly while the session is restoring or re-establishing its connection.</summary>
    [ObservableProperty]
    public partial bool IsReconnecting { get; set; }

    /// <summary>True while the server has not proved its pinned identity, so the app does not connect to it.</summary>
    [ObservableProperty]
    public partial bool IsServerKeyChanged { get; set; }

    /// <summary>What to tell the member while <see cref="IsServerKeyChanged"/>: the server's name and whom to contact.</summary>
    public string ServerKeyChangedMessage
        => _loc.Format(nameof(LocalizationService.ErrorHostKeyChangedMessageFormat), ServerName(_session.Account.Server.HostKey));

    // The default port is not part of the name a member knows the server by.
    private static string ServerName(string hostKey)
        => hostKey.EndsWith(":443", StringComparison.Ordinal) ? hostKey[..^4] : hostKey;

    private void OnServerKeyLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.ServerKeyChangedMessage));
        this.Oversee.NotifyLocaleChanged();
    }

    /// <summary>True while the member may read customer conversations: the phone has no tab for them without it.</summary>
    public bool CanReadCustomerConversations => _omnichannel.Permissions.CanRead;

    /// <summary>Pending incoming friend requests + group invitations count for the left rail badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingContactsBadge))]
    public partial int PendingContactsBadgeCount { get; set; }

    /// <summary>True when there are pending friend requests or group invitations.</summary>
    public bool HasPendingContactsBadge => this.PendingContactsBadgeCount > 0;

    /// <summary>Updates whether non-friend colleagues may send direct messages to the signed-in user.</summary>
    public Task<OpStatus> SetAllowStrangerMessagesPreferenceAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _session.Contacts.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    private void OnContactsSnapshotApplied()
    {
        this.PendingContactsBadgeCount = this.Contacts.PendingTotalCount;
        _contactConversations.SyncStrangerFlags();
        this.ConversationList.MarkContactsInputsApplied();
        this.RefreshConversationList();
        this.Room.Relationship.Refresh();
        this.NewDirectChatDialog.Refresh();
    }

    [RelayCommand]
    private async Task OpenMutualGroupAsync(Guid roomId)
    {
        if (roomId != Guid.Empty)
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
    }

    private async Task RemoveActiveRoomFromListAsync(Guid roomId)
    {
        _closer.Forget(roomId);

        // Another room was opened before the answer came: the member stays in it.
        if (this.Room.ActiveRoomId != Guid.Empty && this.Room.ActiveRoomId != roomId)
        {
            return;
        }

        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
        else
        {
            _closer.CloseActive(closeDetails: true);
        }
    }

    /// <summary>Opens or creates a 1-1 direct conversation with <paramref name="peerMemberId"/>.</summary>
    /// <exception cref="Exception">The server did not open the conversation.</exception>
    public async Task OpenDirectConversationWithMemberAsync(Guid peerMemberId)
    {
        if (!await _contactConversations.StartDirectAsync(peerMemberId).ConfigureAwait(true))
        {
            throw new RefusedException("The direct conversation was not opened.");
        }
    }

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
            if (room.IsGroup && this.Room.ChannelGroup.IsSupported)
            {
                this.Room.EditRoomProfileDialog.Open(room, this.Room.ActiveRoomAvatarBytes, this.Room.ActiveRoomInitials, this.Room.ActiveRoomColorIndex);
                return;
            }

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
            this.Room.EditRoomProfileDialog.Open(room, this.Room.ActiveRoomAvatarBytes, this.Room.ActiveRoomInitials, this.Room.ActiveRoomColorIndex);
        }
    }

    // A group joined elsewhere may not be in the list yet.
    private async Task OpenBrowsedGroupAsync(Guid roomId)
    {
        if (_cache.FindRoom(roomId) is null)
        {
            await _loader.ReloadFromPushAsync().ConfigureAwait(true);
        }

        await _contactConversations.OpenGroupAsync(roomId).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task CreateGroupWithPeerAsync()
    {
        Guid? peer = _cache.FindRoom(this.Room.ActiveRoomId) is { PeerMemberId: Guid peerId } && peerId != Guid.Empty ? peerId : null;
        return this.CreateGroupDialog.OpenWithPreselectedAsync(peer, CancellationToken.None);
    }

    /// <summary>Updates compact-layout mode and resets mobile-only overlays when returning to desktop width.</summary>
    public void SetCompactLayout(bool isCompact)
    {
        _sections.SetCompactLayout(isCompact);
        this.LeaveInboxWithoutItsTab();
    }

    // A phone has no tab for the inbox without the right, so nobody is left standing on it; the wide rail keeps its button.
    private void LeaveInboxWithoutItsTab()
    {
        if (this.Navigation is { IsCompactLayout: true, IsOmnichannelSection: true } && !this.CanReadCustomerConversations)
        {
            _ = _sections.SwitchAsync(WorkspaceSection.InternalChat);
        }
    }

    /// <summary>Activates the <c>Strangers</c> filter pill in the Internal Chat sidebar.</summary>
    [RelayCommand]
    private Task OpenStrangersFilterAsync() => _sections.OpenStrangersAsync();

    /// <summary>Clears the <c>Strangers</c> filter pill and returns to the regular conversation list.</summary>
    [RelayCommand]
    private Task ClearStrangersFilterAsync() => _sections.ClearStrangersAsync();

    /// <summary>Toggles the right-hand contextual details drawer or pushes full-screen Info on mobile.</summary>
    [RelayCommand]
    private void ToggleDetailsPane() => _sections.ToggleDetails();

    // What the header button does when the details are closed; open details come back to their first page.
    private void ShowCustomerDetails()
    {
        if (!(this.Navigation.IsCompactLayout ? this.Navigation.IsMobileDetailsOpen : this.Navigation.IsDetailsPaneOpen))
        {
            _sections.ToggleDetails();
        }

        this.Room.DetailsDrawer.SubPane = DetailsSubPane.Overview;
    }

    /// <summary>Navigates back to the conversation list on narrow/mobile layouts.</summary>
    [RelayCommand]
    private void BackToConversationList() => _sections.BackToList();

    /// <summary>Switches between Internal Chat, Omnichannel Inbox, Contacts, and Mobile Me sections.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SwitchSectionAsync(WorkspaceSection section) => _sections.SwitchAsync(section);

    /// <summary>Leaves the contacts of a phone to where they were opened from.</summary>
    [RelayCommand]
    private Task BackFromContactsAsync() => _sections.SwitchAsync(this.Navigation.ContactsOrigin);
}

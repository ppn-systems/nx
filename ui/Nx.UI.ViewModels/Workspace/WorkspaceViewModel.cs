// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Composer;
using Nx.UI.ViewModels.Timeline;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Main 3-pane workspace ViewModel managing Internal Chat and Omnichannel Inbox for a single isolated server scope.
/// </summary>
public sealed partial class WorkspaceViewModel : ObservableObject, IAsyncDisposable, IOmnichannelActions
{
    private readonly IWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Action? _onBadgeCountsChanged;
    private readonly Action<Guid, string, string>? _onIncomingNotificationCandidate;
    private readonly IFilePickerService _filePickerService;
    private readonly IVideoPlaybackService? _videoPlayback;
    private readonly Func<Guid, Task>? _onOpenMemberProfile;
    private readonly Func<string, Task>? _clipboardTextWriter;
    private readonly Func<Task<IReadOnlyList<PickedMediaFile>>>? _clipboardMediaProvider;
    private readonly Func<bool, Task>? _captureScreenRequested;

    private readonly RoomStateCache _cache = new();
    private readonly WorkspacePreferenceState _preferences = new();
    private readonly RoomMuteCoordinator _muteCoordinator;
    private readonly RoomDraftStore _draftStore = new();
    private readonly RoomPhotoViewerAdapter _photoViewer;
    private readonly ComposerMentionTracker _mentions = new();
    private readonly ComposerMentionDraft _channelMentions = new();
    private readonly Func<Task<string?>>? _clipboardTextProvider;
    private bool _lastSentTypingState;
    private Guid _lastTypingRoomId;
    private string _dismissedClipboardUrl = string.Empty;
    private bool _suppressSelectionCallback;
    private bool _disposed;
    private IReadOnlyList<ChannelAccountNoticeItem> _channelAccountNotices = [];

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
        _clipboardTextProvider = clipboardTextProvider;
        _onIncomingNotificationCandidate = onIncomingNotificationCandidate;
        _filePickerService = filePickerService;
        _videoPlayback = videoPlayback;
        _onOpenMemberProfile = onOpenMemberProfile;
        _clipboardTextWriter = clipboardTextWriter;
        _clipboardMediaProvider = clipboardMediaProvider;
        _captureScreenRequested = captureScreenRequested;
        _muteCoordinator = new RoomMuteCoordinator(_session, _cache, _time, _dispatcher.Post, this.OnRoomPreferencesApplied);

        _session.MessageReceived += this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated += this.OnSessionRoomReadStateUpdated;
        _session.LabelsChanged += this.OnSessionLabelsChanged;
        _session.OmnichannelLabelsChanged += this.OnSessionOmnichannelLabelsChanged;
        _session.OmnichannelConversationChanged += this.OnSessionOmnichannelConversationChanged;
        _session.ChannelAccountNoticesChanged += this.OnSessionChannelAccountNoticesChanged;
        _session.QuickRepliesChanged += this.OnSessionQuickRepliesChanged;
        _session.OmnichannelPermissionsChanged += this.OnSessionOmnichannelPermissionsChanged;
        _channelPermissions = _session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty;
        _session.ContactsChanged += this.OnSessionContactsChanged;
        _session.OrganizationAdminChanged += this.OnSessionOrganizationAdminChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;

        this.Labels = new ConversationLabelManagerViewModel(
            _session,
            _loc,
            () => this.GetRoomsForSection(WorkspaceSection.InternalChat),
            this.OnPersonalLabelsOrFiltersChanged);
        this.OmnichannelLabels = new ConversationLabelManagerViewModel(
            new OmnichannelOrganizationLabelSessionAdapter(_session),
            _loc,
            () => this.GetRoomsForSection(WorkspaceSection.Omnichannel),
            this.OnOmnichannelLabelsOrFiltersChanged,
            isOrganizationScoped: true,
            saveFailureText: status => this.OmnichannelErrorFor(status, OmnichannelErrorKind.Tag))
        {
            CanManage = _channelPermissions.CanAssign,
        };
        _avatars = new AvatarBytesHydrator(_session, _dispatcher);
        this.Contacts = new ContactsViewModel(
            _session,
            _loc,
            _time,
            () => _cache.Rooms,
            () =>
            {
                List<ConversationLabelItem> list = new(this.Labels.Items.Count);
                for (int i = 0; i < this.Labels.Items.Count; i++)
                {
                    ConversationLabelOptionViewModel opt = this.Labels.Items[i];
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
            this.StartDirectChatAsync,
            id => _onOpenMemberProfile is null ? Task.CompletedTask : _onOpenMemberProfile(id),
            this.OpenGroupFromContactsAsync,
            this.LeaveGroupFromContactsAsync,
            this.OnContactsSnapshotApplied,
            this.RequestAvatar,
            this.TryGetAvatar);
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
            this.Labels,
            this.OmnichannelLabels,
            _filePickerService,
            () => this,
            onOpenMemberProfile);
        this.Room.PropertyChanged += this.OnRoomPropertyChanged;
        this.Room.ListInvalidated += this.RefreshConversationList;
        this.Room.TimelineInvalidated += this.RebuildTimeline;
        this.Room.RoomUpdated += this.UpdateCachedRoom;
        this.Room.ManagementSaved += this.ApplyRoomManagementSaved;
        this.Room.HistoryCleared += this.ApplyRoomHistoryCleared;
        this.Room.RoomLeft += this.RemoveActiveRoomFromListAsync;
        this.Room.AvatarLoaded += this.ShowWelcomeAvatar;
        this.Navigation.PropertyChanged += this.OnNavigationPropertyChanged;
        this.ShareModal = new ShareMessageModalViewModel(
            _loc,
            this.ForwardMessageToRoomsCoreAsync);
        this.StickerEmojiPicker = new ComposerEmojiPickerViewModel(
            _loc,
            this.SendPlainMessageDirectAsync,
            this.InsertEmojiIntoComposer);
        this.PollModal = new CreatePollModalViewModel(
            _loc,
            this.SendPlainMessageDirectAsync);
        this.QuickReplyLibrary = new QuickReplyLibraryViewModel(
            _session,
            () => _cache.QuickReplies,
            this.ApplyUpdatedQuickReplies,
            this.InsertQuickReply,
            () => this.CanHandleOmnichannel,
            () => this.CanManageSharedQuickReplies,
            () => this.OmnichannelErrorText = string.Empty,
            status => this.FailOmnichannelAction(status, OmnichannelErrorKind.QuickReply));
        this.CreateGroupModal = new CreateGroupModalViewModel(_session, _loc, () => this.Account.MemberId, ct => _filePickerService.PickImageAsync(ct), created => _cache.InsertRoom(0, created), this.OpenCreatedGroupAsync);
        this.NewDirectChatModal = new NewDirectChatModalViewModel(_session, _loc, () => this.Account, this.StartDirectChatAsync, id => this.Contacts.GetRelationship(id), (id, greeting) => this.Room.SendFriendRequestToPeerAsync(id, greeting, "directory"), () => this.Contacts.RefreshAsync());
        this.Room.FriendRequestSent += () => this.NewDirectChatModal.Refresh();
        this.OmnichannelAssignment = new OmnichannelAssignmentViewModel(_session, _loc, this.Room, () => this.Account, () => this.ShowSelfOnlineStatus, () => this.CanAssignOmnichannel, this.UpdateCachedRoom);
        this.History = new ConversationHistoryViewModel(
            _session.ConversationHistoryClient,
            _loc,
            _time,
            roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached) ? OldestSequencedSeq(cached) : null,
            this.ApplyOlderHistory);
        this.ChannelMentionPicker = new ChannelMentionPickerViewModel(_session.GroupParticipantClient, _loc, () => _cache.FindRoom(this.Room.ActiveRoomId), () => this.IsChannelMentionComposerState);
        this.SharedMedia = new RoomSharedMediaViewModel(_loc, _time, roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) ? messages : null, this.JumpToMessage, this.DownloadAttachmentAsync, this.OpenPhotoViewer, url => this.OpenExternalUriRequested?.Invoke(url), () => this.Room.IsActiveRoomSharingBlocked,
            new SharedMediaItemActions(
                _loc,
                copyText: clipboardTextWriter is null ? null : this.CopyMessageTextCoreAsync,
                copyImage: clipboardImageWriter is null ? null : id => _photoViewer!.CopyPhotoAsync(id),
                forward: id => _photoViewer!.ShareMessage(id),
                saveToDevice: (messageId, objectId, fileName, bytes) => this.OpenAttachmentFolderAsync(messageId, objectId, fileName, bytes, _cache.TryGetSavedAttachmentPath(messageId, out string? saved) ? saved : null),
                deleteForMe: this.DeleteMessageForMeCore));
        this.QuickBoardModal = new QuickBoardModalViewModel(
            _session,
            _loc,
            _time,
            this.Room,
            () => this.IsComposerVisible,
            () => this.IsMobileToolsOpen = false,
            roomId => this.Room.Board.ReloadAsync(roomId),
            this.SendPlainMessageDirectAsync);
        this.SendContactModal = new SendContactModalViewModel(
            _session,
            _loc,
            () => this.IsComposerVisible,
            () => this.IsMobileToolsOpen = false,
            this.SendPlainMessageDirectAsync);
        this.MessageDetails = new MessageDetailsModalViewModel(_loc, roomId => _cache.FindRoom(roomId)?.Title ?? this.Room.ActiveRoomTitle, this.Room.Presence.SeenByDetailText, roomId => _cache.FindRoom(roomId)?.ExternalChannel);
        this.InChatSearch = new RoomInChatSearchViewModel(_session, _loc, _time, this.Room, new MessageJumpCoordinator(this.Room, id => this.SelectRoomAsync(id), this.TryJumpToMessage, this.LoadMessageWindowAsync));
        this.MessageSearch = new SidebarMessageSearchViewModel(_session, _loc, _time, new MessageJumpCoordinator(this.Room, id => this.SelectRoomAsync(id), this.TryJumpToMessage, this.LoadMessageWindowAsync), _cache.FindRoom, () => this.Navigation.ActiveSection, () => { if (this.Navigation.IsCompactLayout) { this.Navigation.IsMobileConversationOpen = true; } });
        this.CustomerChannels = new CustomerChannelsViewModel(_loc, _time, this.Room, () => _cache.Rooms, () => _channelPermissions.CanHandle, this.OpenCustomerChannelAsync);
        this.Room.DetailsDrawer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DetailsDrawerViewModel.SubPane))
            {
                this.SharedMedia.ClearSelection();
            }
        };
        _photoViewer = new RoomPhotoViewerAdapter(
            _session,
            _loc,
            _time,
            this.Room,
            _filePickerService,
            clipboardImageWriter,
            roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) ? messages : null,
            this.ApplyPhotoReactions,
            this.OpenShareMessageModalCore);
        this.PhotoViewer = _photoViewer.Viewer;
        this.AttachSessionEvents();
    }

    /// <summary>Opens the Photo Viewer focused on the image attached to <paramref name="targetMessageId"/>.</summary>
    public void OpenPhotoViewer(Guid targetMessageId) => _photoViewer.Open(targetMessageId);

    /// <summary>Raised when the View should scroll the timeline to the bottom.</summary>
    public event Action? ScrollToBottomRequested;

    /// <summary>Raised when the View should scroll a specific timeline entry into view.</summary>
    public event Action<TimelineEntryViewModel>? ScrollToEntryRequested;

    /// <summary>Raised when the View should focus the composer input and move the caret to the end.</summary>
    public event Action? FocusComposerRequested;

    /// <summary>Raised when the View should open an external HTTP/HTTPS/mailto link in the system browser.</summary>
    public event Action<string>? OpenExternalUriRequested;

    /// <summary>Section, compact layout, open mobile screens, details pane and bottom bar.</summary>
    public WorkspaceNavigationViewModel Navigation { get; } = new();

    /// <summary>The open room.</summary>
    public ActiveRoomViewModel Room { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Agent receive status of the signed-in member and the supervisor team view.</summary>
    public AgentAvailabilityViewModel AgentStatus => field ??= new(_session, _dispatcher);

    /// <summary>Personal conversation label manager and sidebar multi-label filter controller for Internal Chat.</summary>
    public ConversationLabelManagerViewModel Labels { get; }

    /// <summary>Organization-shared label manager and sidebar multi-label filter controller for Omnichannel.</summary>
    public ConversationLabelManagerViewModel OmnichannelLabels { get; }

    /// <summary>Active label manager matching the current workspace section.</summary>
    public ConversationLabelManagerViewModel ActiveLabels
        => this.Navigation.IsOmnichannelSection ? this.OmnichannelLabels : this.Labels;

    /// <summary>Multi-destination message forwarding / share modal controller.</summary>
    public ShareMessageModalViewModel ShareModal { get; }

    /// <summary>Tabbed Sticker &amp; Emoji picker controller for the composer.</summary>
    public ComposerEmojiPickerViewModel StickerEmojiPicker { get; }

    /// <summary>Create Poll modal controller.</summary>
    public CreatePollModalViewModel PollModal { get; }

    /// <summary>Quick-reply library: toolbar flyout list, search and create/edit/delete editor.</summary>
    public QuickReplyLibraryViewModel QuickReplyLibrary { get; }

    /// <summary>Create Group modal: invite-only group with selected colleagues and optional avatar.</summary>
    public CreateGroupModalViewModel CreateGroupModal { get; }

    /// <summary>New 1-1 Direct Chat colleague picker with friend-request actions.</summary>
    public NewDirectChatModalViewModel NewDirectChatModal { get; }

    /// <summary>Omnichannel assignment panel: assigned agents, assignee picker, assign-to-me and unassign-all.</summary>
    public OmnichannelAssignmentViewModel OmnichannelAssignment { get; }

    /// <summary>"Customer channels" card of the omnichannel details.</summary>
    public CustomerChannelsViewModel CustomerChannels { get; }

    /// <summary>Gets the older-history strip state of the active conversation.</summary>
    public ConversationHistoryViewModel History { get; }

    /// <summary>Gets the @mention participant picker for omnichannel group conversations.</summary>
    public ChannelMentionPickerViewModel ChannelMentionPicker { get; }

    /// <summary>Caret index in <see cref="ComposerText"/> as pushed by the view; <see cref="int.MaxValue"/> means end of text.</summary>
    public int ComposerCaretIndex { get; set; } = int.MaxValue;

    private bool IsChannelMentionComposerState
        => this.Room.IsOmnichannelRoom
            && !this.IsInternalNoteMode
            && this.ActiveQuoteReply is null
            && this.PendingAttachments.Count == 0
            && !this.IsSendBlocked;

    /// <summary>Shared photos, videos, files and links of the active room.</summary>
    public RoomSharedMediaViewModel SharedMedia { get; }

    /// <summary>Quick Reminder/Note composer-tool modal.</summary>
    public QuickBoardModalViewModel QuickBoardModal { get; }

    /// <summary>Send Contact Card composer-tool modal.</summary>
    public SendContactModalViewModel SendContactModal { get; }

    /// <summary>Message Details modal.</summary>
    public MessageDetailsModalViewModel MessageDetails { get; }

    /// <summary>In-chat search of the details drawer.</summary>
    public RoomInChatSearchViewModel InChatSearch { get; }

    /// <summary>Message hits of the main sidebar search box.</summary>
    public SidebarMessageSearchViewModel MessageSearch { get; }

    /// <summary>Dark Zalo-style Photo Viewer controller for inspecting conversation images.</summary>
    public PhotoViewerViewModel PhotoViewer { get; }

    /// <summary>Intra-organization Contacts, Joined Groups, Friend Requests &amp; Group Invitations controller.</summary>
    public ContactsViewModel Contacts { get; }

    /// <summary>Queued images or files staged in the composer tray.</summary>
    public ObservableRangeList<PendingAttachmentItemViewModel> PendingAttachments { get; } = [];

    /// <summary>Signed-in account and server descriptor for this scope.</summary>
    public ServerAccountDescriptor Account => _session.Account;

    /// <summary>Active workspace session.</summary>
    public IWorkspaceSession Session => _session;

    /// <summary>Filtered conversations shown in the sidebar.</summary>
    public ObservableRangeList<ConversationListItemViewModel> Conversations { get; } = [];

    /// <summary>Filter pills shown above <see cref="Conversations"/>.</summary>
    public ObservableRangeList<FilterTabItemViewModel> FilterTabs { get; } = [];

    /// <summary>Chronological timeline rows (separators, system events, message bubbles).</summary>
    public ObservableRangeList<TimelineEntryViewModel> TimelineEntries { get; } = [];

    /// <summary>Quick replies shown in the omnichannel details drawer.</summary>
    public ObservableRangeList<QuickReplyTemplate> DrawerQuickReplies { get; } = [];

    /// <summary>Autocomplete suggestions for <c>@</c> mentions or <c>/</c> quick replies.</summary>
    public ObservableRangeList<ComposerSuggestionItemViewModel> Suggestions { get; } = [];

    /// <summary>Active conversation filter pill.</summary>
    [ObservableProperty]
    public partial ConversationFilterKind ActiveFilter { get; set; } = ConversationFilterKind.All;

    /// <summary>Diacritic-insensitive room search query.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Currently selected sidebar conversation item.</summary>
    [ObservableProperty]
    public partial ConversationListItemViewModel? SelectedConversation { get; set; }

    private void NotifySharingBlockedSurfaces()
    {
        this.Room.NotifySharingBlockedChanged();
        this.SharedMedia.NotifySharingBlockedChanged();
        this.PhotoViewer.IsSharingBlocked = _cache.FindRoom(this.Room.ActiveRoomId) is { Section: not WorkspaceSection.Omnichannel, IsSharingBlocked: true };
    }

    private void OnRoomPreferencesApplied()
    {
        this.Room.NotifyMuteStateChanged();
        this.RefreshConversationList();
        bool blocked = this.Room.IsRoomSharingBlocked(this.Room.ActiveRoomId);
        this.NotifySharingBlockedSurfaces();
        this.Room.RoomActions.SharingBlocked.IsBlocked = _cache.FindRoom(this.Room.ActiveRoomId)?.IsSharingBlocked ?? false;
        if (this.TimelineEntries.OfType<MessageEntryViewModel>().Any(e => e.IsSharingBlocked != blocked))
        {
            if (_cache.FindRoom(this.Room.ActiveRoomId) is { } room)
            {
                this.RebuildTimeline(room);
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
            this.RebuildTimeline(updated);
        }
    }

    /// <summary>Composer input text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendMessage)), NotifyPropertyChangedFor(nameof(MentionLimitText))]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer)), NotifyPropertyChangedFor(nameof(HasComposerContent))]
    public partial string ComposerText { get; set; } = string.Empty;

    /// <summary>IME composition text not yet committed into <see cref="ComposerText"/>; pushed by the view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer)), NotifyPropertyChangedFor(nameof(HasComposerContent))]
    public partial string ComposerPreeditText { get; set; } = string.Empty;

    /// <summary>The selection the active composition replaces, pushed by the view; <see langword="null"/> means at the caret.</summary>
    public (int Start, int End)? ComposerSelection { get; set; }

    /// <summary>Current omnichannel composer mode (<c>PublicReply</c> vs <c>InternalNote</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalNoteMode))]
    [NotifyPropertyChangedFor(nameof(ComposerWatermark))]
    [NotifyPropertyChangedFor(nameof(SendButtonLabel))]
    [NotifyPropertyChangedFor(nameof(IsSendBlocked))]
    [NotifyPropertyChangedFor(nameof(IsComposerInputEnabled))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer))]
    public partial ComposerMode ActiveComposerMode { get; set; } = ComposerMode.PublicReply;

    /// <summary>Active inline quote-reply target shown above the composer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveQuoteReply))]
    [NotifyPropertyChangedFor(nameof(QuoteReplyAuthor))]
    [NotifyPropertyChangedFor(nameof(QuoteReplySnippet))]
    public partial QuoteReplyPreview? ActiveQuoteReply { get; set; }

    /// <summary>True while the composer autocomplete popup is open.</summary>
    [ObservableProperty]
    public partial bool HasSuggestions { get; set; }

    /// <summary>True when the timeline viewport is near the bottom.</summary>
    [ObservableProperty]
    public partial bool IsAtBottom { get; set; } = true;

    /// <summary>Number of new incoming messages received while the user is scrolled up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFloatingNewMessages))]
    [NotifyPropertyChangedFor(nameof(FloatingNewMessagesText))]
    public partial int FloatingNewMessageCount { get; set; }

    /// <summary>True when the expandable mobile 4x2 composer tool grid is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileToolsPanelVisible))]
    public partial bool IsMobileToolsOpen { get; set; }

    /// <summary>True when the mobile inline quick-replies drawer below the composer is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileQuickRepliesPanelVisible))]
    public partial bool IsMobileQuickRepliesOpen { get; set; }

    /// <summary>True when the mobile inline sticker/emoji drawer below the composer is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileStickerPanelVisible))]
    public partial bool IsMobileStickerOpen { get; set; }

    /// <summary>Total unread count for Internal Chat section badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInternalUnread))]
    [NotifyPropertyChangedFor(nameof(InternalUnreadBadgeText))]
    public partial int InternalUnreadTotal { get; set; }

    /// <summary>Total unread count for Omnichannel section badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelUnread))]
    [NotifyPropertyChangedFor(nameof(OmnichannelUnreadBadgeText))]
    public partial int OmnichannelUnreadTotal { get; set; }

    /// <summary>Total mention + DM unread count for server rail badge.</summary>
    public int ScopePriorityBadgeCount { get; private set; }

    /// <summary>True when plain channel unreads exist in this scope.</summary>
    public bool ScopeHasPlainUnread { get; private set; }

    /// <summary>Customer handle for the omnichannel details drawer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomerHandle))]
    public partial string DetailsCustomerHandle { get; set; } = string.Empty;

    /// <summary>True when the customer has a phone or handle to copy.</summary>
    public bool HasCustomerHandle => !string.IsNullOrWhiteSpace(this.DetailsCustomerHandle);

    /// <summary>24-hour Messenger reply window status.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessengerWindowStatus))]
    public partial string DetailsMessengerWindow { get; set; } = string.Empty;

    /// <summary>When <see langword="true"/>, Enter sends messages; when <see langword="false"/>, Ctrl+Enter sends.</summary>
    [ObservableProperty]
    public partial bool SendOnEnter { get; set; } = true;

    /// <summary>Whether to apply a subtle tint to the timeline background.</summary>
    [ObservableProperty]
    public partial bool UseConversationTintBackground { get; set; }

    /// <summary>Whether the signed-in user's online presence indicator is visible.</summary>
    [ObservableProperty]
    public partial bool ShowSelfOnlineStatus { get; set; } = true;

    /// <summary>True when the composer is actively broadcasting a typing state.</summary>
    [ObservableProperty]
    public partial bool IsShowingTypingIndicator { get; set; }

    /// <summary>First HTTP/HTTPS URL detected on the clipboard when link suggestions are enabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestedClipboardLink))]
    public partial string SuggestedClipboardLink { get; set; } = string.Empty;

    /// <summary>True when the rich text formatting bar below the composer is visible.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ComposerWatermark))]
    public partial bool IsFormattingToolbarOpen { get; set; }

    /// <summary>Preferred screenshot mode (<see langword="true"/> = include Nx window, <see langword="false"/> = clean).</summary>
    [ObservableProperty]
    public partial bool PreferScreenshotWithWindow { get; set; } = true;

    /// <summary>True when the mobile 4x2 colorful tool grid below the composer should be visible.</summary>
    public bool IsMobileToolsPanelVisible => this.Navigation.IsCompactLayout && this.IsMobileToolsOpen;

    /// <summary>True when the mobile inline quick-replies drawer should be visible.</summary>
    public bool IsMobileQuickRepliesPanelVisible => this.Navigation.IsCompactLayout && this.IsMobileQuickRepliesOpen;

    /// <summary>True when the mobile inline sticker/emoji drawer should be visible.</summary>
    public bool IsMobileStickerPanelVisible => this.Navigation.IsCompactLayout && this.IsMobileStickerOpen;

    /// <summary>Formatted badge text for Internal Chat unread messages.</summary>
    public string InternalUnreadBadgeText
        => this.InternalUnreadTotal > 5 ? "5+" : this.InternalUnreadTotal.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formatted badge text for Omnichannel unread messages.</summary>
    public string OmnichannelUnreadBadgeText
        => this.OmnichannelUnreadTotal > 5 ? "5+" : this.OmnichannelUnreadTotal.ToString(CultureInfo.InvariantCulture);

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
            this.IsMobileToolsOpen = false;
            this.IsMobileQuickRepliesOpen = false;
            this.IsMobileStickerOpen = false;
            if (this.Navigation.ActiveSection == WorkspaceSection.PersonalMe)
            {
                _ = this.SwitchSectionAsync(WorkspaceSection.InternalChat);
            }
        }
    }

    /// <summary>True when the composer should be visible (hidden in audited Oversee mode).</summary>
    public bool IsComposerVisible => this.Room.HasSelectedRoom && !this.Room.IsOverseeReadOnly;

    /// <summary>True when sending an omnichannel internal note.</summary>
    public bool IsInternalNoteMode => this.Room.IsOmnichannelRoom && this.ActiveComposerMode == ComposerMode.InternalNote;

    /// <summary>True when an inline quote-reply target is attached to the composer.</summary>
    public bool HasActiveQuoteReply => this.ActiveQuoteReply is not null;

    /// <summary>Author name of the active quote-reply target.</summary>
    public string QuoteReplyAuthor => this.ActiveQuoteReply?.AuthorName ?? string.Empty;

    /// <summary>Snippet text of the active quote-reply target.</summary>
    public string QuoteReplySnippet => this.ActiveQuoteReply?.Snippet ?? string.Empty;

    /// <summary>True when there are unread messages queued below the viewport.</summary>
    public bool HasFloatingNewMessages => this.FloatingNewMessageCount > 0;

    /// <summary>Localized floating pill text for new messages below the viewport.</summary>
    public string FloatingNewMessagesText => _loc.FormatNewMessagesPill(this.FloatingNewMessageCount);

    /// <summary>True when Internal Chat has unread messages.</summary>
    public bool HasInternalUnread => this.InternalUnreadTotal > 0;

    /// <summary>True when Omnichannel has unread messages.</summary>
    public bool HasOmnichannelUnread => this.OmnichannelUnreadTotal > 0;

    /// <summary>True when Messenger 24-hour window badge is present.</summary>
    public bool HasMessengerWindowStatus => !string.IsNullOrWhiteSpace(this.DetailsMessengerWindow);

    /// <summary>True when a public reply cannot be sent; internal notes stay possible.</summary>
    public bool IsSendBlocked => (this.Room.IsOmnichannelRoom && this.Room.IsExternalSendUnavailable && !this.IsInternalNoteMode) || this.Room.ActiveRoomRefusesSend;

    /// <summary>True when the composer text input accepts typing.</summary>
    public bool IsComposerInputEnabled => !this.IsSendBlocked;

    /// <summary>Neutral line shown above a disabled reply input. Never names a state or a reason.</summary>
    public string SendUnavailableText => _loc.Get("OmnichannelSendUnavailableText");

    /// <summary>True when at least one Zalo account needs to be signed in again (managers only).</summary>
    public bool HasChannelAccountNotice => _channelAccountNotices.Count > 0;

    /// <summary>Localized manager notice about Zalo accounts that need to be signed in again.</summary>
    public string ChannelAccountNoticeText => _channelAccountNotices.Count switch
    {
        0 => string.Empty,
        1 => _loc.Format("ChannelAccountReloginNoticeFormat", _channelAccountNotices[0].DisplayName),
        _ => _loc.Format("ChannelAccountReloginNoticeManyFormat", _channelAccountNotices.Count),
    };

    /// <summary>True when the Send button can submit a message.</summary>
    public bool CanSendMessage => this.CanSend(this.ComposerText);

    /// <summary>True when Send can submit what the composer will hold once the IME composition is committed.</summary>
    public bool CanSubmitComposer => this.CanSend(this.ComposerTextWithPreedit);

    /// <summary>True when the composer holds text, an active composition or a queued attachment.</summary>
    public bool HasComposerContent
        => !string.IsNullOrWhiteSpace(this.ComposerText) || !string.IsNullOrWhiteSpace(this.ComposerPreeditText) || this.PendingAttachments.Count > 0;

    private string ComposerTextWithPreedit
    {
        get
        {
            if (this.ComposerPreeditText.Length == 0)
            {
                return this.ComposerText;
            }

            (int start, int end) = this.ComposerSelection ?? (this.ComposerCaretIndex, this.ComposerCaretIndex);
            return ComposerCommit.Apply(this.ComposerText, start, end, this.ComposerPreeditText).Text;
        }
    }

    private bool CanSend(string text)
        => this.IsComposerVisible
            && !this.IsSendBlocked
            && !(this.IsInternalNoteMode && this.PendingAttachments.Count > 0)
            && ComposerLimits.BodyFits(text, this.Room.IsOmnichannelRoom, this.IsInternalNoteMode)
            && (!string.IsNullOrWhiteSpace(text) || this.PendingAttachments.Count > 0)
            && string.IsNullOrEmpty(_mentions.LimitText(text, _cache.ActiveMembers, this.Account.MemberId, this.Room.IsGroupOrChannel && !this.Room.IsOmnichannelRoom, _loc));

    /// <summary>True when a clipboard link suggestion bar should be displayed above the composer.</summary>
    public bool HasSuggestedClipboardLink => !string.IsNullOrEmpty(this.SuggestedClipboardLink);

    /// <summary>True when at least one attachment is queued for sending.</summary>
    public bool HasPendingAttachment => this.PendingAttachments.Count > 0;

    /// <summary>Formatted header label describing the queued attachments (e.g. <c>1 photo</c>).</summary>
    public string PendingAttachmentsHeaderText
    {
        get
        {
            if (this.PendingAttachments.Count == 0)
            {
                return string.Empty;
            }

            bool allImages = true;
            for (int i = 0; i < this.PendingAttachments.Count; i++)
            {
                if (!this.PendingAttachments[i].IsImage)
                {
                    allImages = false;
                    break;
                }
            }

            return allImages
                ? _loc.Format("ComposerPendingPhotosCountFormat", this.PendingAttachments.Count)
                : _loc.Format("ComposerPendingFilesCountFormat", this.PendingAttachments.Count);
        }
    }

    /// <summary>Formatted label describing the first queued attachment.</summary>
    public string PendingAttachmentLabel
        => this.PendingAttachments.Count == 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"{this.PendingAttachments[0].FileName} ({this.PendingAttachments[0].Preview.FileSizeLabel})");

    /// <summary>Localized composer placeholder text.</summary>
    public string ComposerWatermark
        => this.IsInternalNoteMode
            ? _loc.Get("ComposerNotePlaceholder")
            : (this.IsFormattingToolbarOpen
                ? _loc.ComposerFormatWatermark
                : (this.Room.IsOmnichannelRoom
                    ? _loc.Get("ComposerOmnichannelReplyPlaceholder")
                    : _loc.Format("ComposerPublicPlaceholder", this.Room.ActiveRoomTitle).Trim()));

    /// <summary>Localized send button label.</summary>
    public string SendButtonLabel
        => this.IsInternalNoteMode
            ? _loc.Get("SaveNoteActionLabel")
            : _loc.Get("SendActionLabel");

    /// <summary>Applies live user preferences from <see cref="Settings.SettingsViewModel"/>.</summary>
    public void ApplyPreferences(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        WorkspacePreferences previous = _preferences.Current;
        WorkspacePreferences next = WorkspacePreferences.From(preferences);
        bool onlineStatusChanged = this.ShowSelfOnlineStatus != preferences.ShowOnlineStatus;
        bool preloadChanged = previous.AutoPreloadMediaOnSync != next.AutoPreloadMediaOnSync;
        bool suggestLinksEnabledNow = !previous.SuggestClipboardLinks && next.SuggestClipboardLinks;

        this.SendOnEnter = preferences.SendOnEnter;
        this.UseConversationTintBackground = preferences.UseConversationTintBackground;
        this.ShowSelfOnlineStatus = preferences.ShowOnlineStatus;
        _preferences.ShowSelfOnlineStatus = preferences.ShowOnlineStatus;
        _preferences.Current = next;

        if (!_preferences.Current.AutoRestoreDrafts)
        {
            foreach (Guid draftRoomId in _draftStore.RoomIds.ToArray())
            {
                _ = _session.SaveDraftAsync(draftRoomId, null, CancellationToken.None);
            }

            _draftStore.ClearAll();
        }

        if (!_preferences.Current.SuggestClipboardLinks)
        {
            this.SuggestedClipboardLink = string.Empty;
        }
        else if (suggestLinksEnabledNow)
        {
            _ = this.RefreshClipboardSuggestionAsync();
        }

        this.UpdateTypingState();
        this.UpdateSuggestions(this.ComposerText);

        if (onlineStatusChanged && _cache.ActiveMembers.Count > 0)
        {
            this.Room.RoomMembers.Rebuild(_cache.ActiveMembers, this.Room.CanManageActiveRoom);
        }

        if (preloadChanged)
        {
            ConversationRoomItem? activeRoom = _cache.FindRoom(this.Room.ActiveRoomId);
            if (activeRoom is not null)
            {
                this.RebuildTimeline(activeRoom);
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
            IReadOnlyList<ConversationRoomItem> cachedRooms = await _session.LoadCachedRoomsAsync(ct).ConfigureAwait(true);
            IReadOnlyList<ConversationLabelItem> cachedLabels = await _session.LoadCachedLabelsAsync(ct).ConfigureAwait(true);
            IReadOnlyDictionary<Guid, string> savedPaths = await _session.LoadSavedAttachmentPathsAsync(ct).ConfigureAwait(true);
            _cache.LoadSavedAttachmentPaths(savedPaths);
            if (_preferences.Current.AutoRestoreDrafts)
            {
                IReadOnlyDictionary<Guid, RoomDraftState> drafts = await _session.LoadDraftsAsync(ct).ConfigureAwait(true);
                _draftStore.Load(drafts);
            }

            if (cachedRooms.Count == 0)
            {
                return false;
            }

            _cache.ReplaceMetadata(cachedRooms, _cache.QuickReplies);
            this.Room.NotifySharingBlockedChanged();
            this.Labels.ApplyLabels(cachedLabels);
            this.RebuildFilterTabs();
            this.RefreshConversationList();

            if (this.Conversations.Count > 0)
            {
                await this.SelectRoomCoreAsync(this.ResolveInitialRoomId(), true, ct).ConfigureAwait(true);
            }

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
        IReadOnlyList<ConversationRoomItem> rooms = await _session.LoadRoomsAsync(ct).ConfigureAwait(true);
        LoadQuickRepliesResult repliesResult = await _session.LoadQuickRepliesAsync(ct).ConfigureAwait(true);
        IReadOnlyList<QuickReplyTemplate> replies = repliesResult?.Templates ?? [];
        if (repliesResult is not null && repliesResult.Status is not (OpStatus.Ok or OpStatus.Forbidden))
        {
            this.OmnichannelErrorText = _loc.OmnichannelLoadFailed;
        }
        IReadOnlyList<ConversationLabelItem> labels = await _session.LoadLabelsAsync(ct).ConfigureAwait(true);
        IReadOnlyList<ConversationLabelItem> omnichannelLabels = await _session.LoadOmnichannelLabelsAsync(ct).ConfigureAwait(true);
        this.ApplyChannelAccountNotices(await _session.LoadChannelAccountNoticesAsync(ct).ConfigureAwait(true));

        this.ApplyOmnichannelPermissions(_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty);
        _cache.ReplaceMetadata(rooms, replies);
        this.Room.NotifySharingBlockedChanged();
        this.DrawerQuickReplies.ReplaceAll(replies);
        this.QuickReplyLibrary.Rebuild(replies);
        this.Labels.ApplyLabels(labels);
        this.OmnichannelLabels.ApplyLabels(omnichannelLabels);
        await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);

        this.RebuildFilterTabs();
        this.RefreshConversationList();
        this.OmnichannelAssignment.RefreshLocalizedText();
        this.Room.GroupParticipants.RefreshLocalizedText();
        this.History.RefreshLocalizedText();
        this.ChannelMentionPicker.RefreshLocalizedText();

        if (this.Conversations.Count > 0)
        {
            if (renderedFromCache)
            {
                // Persist the composer text before the active room is re-selected, then force a delta refresh of it.
                this.SaveActiveDraft();
                _cache.ClearMessages();
            }

            await this.SelectRoomAsync(this.ResolveInitialRoomId(), ct).ConfigureAwait(true);
        }
    }

    private Guid ResolveInitialRoomId()
    {
        Guid preferredRoomId = this.Room.ActiveRoomId;
        ConversationListItemViewModel? preferred = preferredRoomId != Guid.Empty
            ? this.FindConversationItem(preferredRoomId)
            : null;
        return preferred?.RoomId ?? this.Conversations[0].RoomId;
    }

    /// <summary>Clears cached room timelines and performs a fresh synchronization from the active session.</summary>
    public async Task SyncWorkspaceAsync(CancellationToken ct = default)
    {
        _cache.ClearMessages();
        await this.InitializeAsync(ct).ConfigureAwait(true);
    }

    /// <summary>Selects a room, saves outgoing drafts, loads messages, and restores the target draft.</summary>
    public Task SelectRoomAsync(Guid roomId, CancellationToken ct = default)
        => this.SelectRoomCoreAsync(roomId, false, ct);

    private async Task SelectRoomCoreAsync(Guid roomId, bool cacheOnly, CancellationToken ct)
    {
        if (this.Room.ActiveRoomId != Guid.Empty && this.Room.ActiveRoomId != roomId)
        {
            if (_lastSentTypingState)
            {
                _lastSentTypingState = false;
                this.IsShowingTypingIndicator = false;
                _ = _session.SendTypingAsync(this.Room.ActiveRoomId, false, ct);
            }

            this.SaveActiveDraft();
        }

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return;
        }

        this.Room.ShowIdentity(room);
        this.History.SetRoom(room);
        this.CustomerChannels.Refresh();
        this.Room.ShowSendState(room);
        _friendRequestModal?.NotifyAvailabilityChanged();
        this.Room.ShowPinnedAndSubtitle(room);

        this.OmnichannelAssignment.Summary = room.AssigneeName;
        this.DetailsCustomerHandle = room.CustomerHandle;
        this.DetailsMessengerWindow = room.MessengerWindowStatus;
        this.IsEditingCustomerInfo = false;
        this.IsCustomerHandleCopied = false;

        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
        this.Navigation.IsMobileConversationOpen = true;

        foreach (ConversationListItemViewModel conv in this.Conversations)
        {
            conv.IsSelected = conv.RoomId == roomId;
        }

        _suppressSelectionCallback = true;
        try
        {
            this.SelectedConversation = this.FindConversationItem(roomId);
        }
        finally
        {
            _suppressSelectionCallback = false;
        }

        this.RestoreDraftForRoom(roomId);
        this.Room.RefreshActivePeerRelationship();

        if (!_cache.HasLoadedMessages(roomId))
        {
            // Cache-first: render what is on disk before any network call.
            IReadOnlyList<ChatMessageItem> cachedMessages = await _session.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(true);
            IReadOnlyList<ConversationMemberItem> cachedMembers = await _session.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(true);
            if (cachedMessages.Count > 0 && this.Room.ActiveRoomId == roomId)
            {
                _cache.SetRoomMessages(roomId, cachedMessages);
                _cache.SetActiveMembers(cachedMembers);
                this.RebuildTimeline(room);
                this.ScrollToBottomRequested?.Invoke();
            }

            if (cacheOnly)
            {
                return;
            }

            IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
            _cache.SetRoomMessages(roomId, loaded);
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

        this.RebuildTimeline(room);
        this.ScrollToBottomRequested?.Invoke();
        await this.RefreshRoomDetailsAsync(room, members, ct).ConfigureAwait(true);

        await this.MarkRoomReadIfNeededAsync(room, ct).ConfigureAwait(true);
        await this.ClearManualUnreadOnOpenAsync(room, ct).ConfigureAwait(true);

        await this.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
    }

    private async Task MarkRoomReadIfNeededAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (room.UnreadCount <= 0 && room.MentionCount <= 0)
        {
            return;
        }

        await _session.MarkReadAsync(room.RoomId, room.LastSeq, ct).ConfigureAwait(true);

        this.UpdateRoomReadStateLocal(room.RoomId, room.LastSeq, 0);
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
        this.DetachConnection();
        _session.MessageReceived -= this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated -= this.OnSessionRoomReadStateUpdated;
        _session.LabelsChanged -= this.OnSessionLabelsChanged;
        _session.OmnichannelLabelsChanged -= this.OnSessionOmnichannelLabelsChanged;
        _session.OmnichannelConversationChanged -= this.OnSessionOmnichannelConversationChanged;
        _session.ChannelAccountNoticesChanged -= this.OnSessionChannelAccountNoticesChanged;
        _session.QuickRepliesChanged -= this.OnSessionQuickRepliesChanged;
        _session.OmnichannelPermissionsChanged -= this.OnSessionOmnichannelPermissionsChanged;
        _session.ContactsChanged -= this.OnSessionContactsChanged;
        _session.OrganizationAdminChanged -= this.OnSessionOrganizationAdminChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Room.Presence.Dispose();
        _muteCoordinator.Dispose();
        _friendRequestModal?.Dispose();
        this.Room.GroupParticipants.Dispose();
        this.History.Dispose();
        this.ChannelMentionPicker.Dispose();
        await _session.DisposeAsync().ConfigureAwait(true);
    }

    // The room's dependants that the composer still derives here.
    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ActiveRoomViewModel.IsOmnichannelRoom):
                this.OmnichannelAssignment.NotifyActiveRoomKindChanged();
                this.OnPropertyChanged(nameof(this.IsComposerVisible));
                this.OnPropertyChanged(nameof(this.ComposerWatermark));
                this.OnPropertyChanged(nameof(this.IsInternalNoteMode));
                this.OnPropertyChanged(nameof(this.SendButtonLabel));
                this.OnPropertyChanged(nameof(this.IsSendBlocked));
                this.OnPropertyChanged(nameof(this.IsComposerInputEnabled));
                this.OnPropertyChanged(nameof(this.CanSendMessage));
                this.OnPropertyChanged(nameof(this.CanSubmitComposer));
                break;
            case nameof(ActiveRoomViewModel.IsExternalSendUnavailable):
            case nameof(ActiveRoomViewModel.ActiveRoomRefusesSend):
                this.OnPropertyChanged(nameof(this.IsSendBlocked));
                this.OnPropertyChanged(nameof(this.IsComposerInputEnabled));
                this.OnPropertyChanged(nameof(this.CanSendMessage));
                this.OnPropertyChanged(nameof(this.CanSubmitComposer));
                break;
            case nameof(ActiveRoomViewModel.ActiveRoomTitle):
                this.OnPropertyChanged(nameof(this.ComposerWatermark));
                break;
            case nameof(ActiveRoomViewModel.IsOverseeReadOnly):
                this.OnPropertyChanged(nameof(this.IsComposerVisible));
                break;
            default:
                break;
        }
    }

    private void ShowWelcomeAvatar(byte[] bytes)
    {
        if (this.TimelineEntries.Count > 0 && this.TimelineEntries[0] is GroupWelcomeEntryViewModel welcome)
        {
            welcome.AvatarBytes = bytes;
        }
    }

    OmnichannelPermissionSet IOmnichannelActions.Permissions => _channelPermissions;

    void IOmnichannelActions.ClearError() => this.OmnichannelErrorText = string.Empty;

    void IOmnichannelActions.Fail(OpStatus status, OmnichannelErrorKind kind) => this.FailOmnichannelAction(status, kind);

    private async Task RefreshRoomDetailsAsync(
        ConversationRoomItem room,
        IReadOnlyList<ConversationMemberItem> members,
        CancellationToken ct)
    {
        this.Room.ShowDetails(room, members);
        await this.RefreshOmnichannelDetailsAsync(room, ct).ConfigureAwait(true);
        this.SharedMedia.Rebuild(room.RoomId);
        this.InChatSearch.Reset();
        await this.Room.LoadDetailsAsync(room, ct).ConfigureAwait(true);
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceNavigationViewModel.ActiveSection):
                this.OnPropertyChanged(nameof(this.ActiveLabels));
                break;
            case nameof(WorkspaceNavigationViewModel.IsCompactLayout):
                this.OnPropertyChanged(nameof(this.IsMobileToolsPanelVisible));
                this.OnPropertyChanged(nameof(this.IsMobileQuickRepliesPanelVisible));
                this.OnPropertyChanged(nameof(this.IsMobileStickerPanelVisible));
                break;
            default:
                break;
        }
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
            this.Room.RebuildQuickRoomLabelsFromManager(room);
        }

        this.RefreshConversationList();
    }

    private void OnOmnichannelLabelsOrFiltersChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null && room.Section == WorkspaceSection.Omnichannel)
        {
            this.Room.RebuildQuickRoomLabelsFromManager(room);
        }

        this.RefreshConversationList();
    }

    private void OnSessionLabelsChanged(IReadOnlyList<ConversationLabelItem> labels)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.Labels.ApplyLabels(labels);
            }
        });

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
                this.OmnichannelLabels.ApplyLabels(labels);
            }
        });

    private void OnLocaleChanged()
    {
        this.Labels.NotifyLocaleChanged();
        this.OmnichannelLabels.NotifyLocaleChanged();
        this.Contacts.RebuildViews();
        this.Room.NotifyLocaleChanged();
        this.OnPropertyChanged(nameof(this.ComposerWatermark));
        this.OnPropertyChanged(nameof(this.SendButtonLabel));
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));

        this.RebuildFilterTabs();
        this.RefreshConversationList();
        this.OmnichannelAssignment.RefreshLocalizedText();
        this.Room.GroupParticipants.RefreshLocalizedText();
        this.History.RefreshLocalizedText();
        this.ChannelMentionPicker.RefreshLocalizedText();

        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null)
        {
            this.Room.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);
            this.RebuildTimeline(room);
        }
    }
}

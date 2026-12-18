// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Timeline;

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
    private readonly Action<Guid, string, string>? _onIncomingNotificationCandidate;
    private readonly IFilePickerService _filePickerService;
    private readonly Func<Guid, Task>? _onOpenMemberProfile;
    private readonly Func<string, Task>? _clipboardTextWriter;
    private readonly Func<byte[], Task>? _clipboardImageWriter;
    private readonly Func<Task<IReadOnlyList<PickedMediaFile>>>? _clipboardMediaProvider;
    private readonly Func<bool, Task>? _captureScreenRequested;

    private readonly RoomStateCache _cache = new();
    private readonly RoomDraftStore _draftStore = new();
    private readonly List<Guid> _pendingMentionIds = [];
    private Func<Task<string?>>? _clipboardTextProvider;
    private bool _autoRestoreDrafts = true;
    private bool _sendReadReceipts = true;
    private bool _sendTypingIndicator = true;
    private bool _autoPreloadMediaOnSync = true;
    private bool _suggestClipboardLinks;
    private bool _enableMentionSuggestions = true;
    private bool _enableQuickReplySuggestions = true;
    private bool _enableEmojiShortcuts = true;
    private bool _lastSentTypingState;
    private readonly List<ConversationMemberItem> _allDirectoryColleagues = [];
    private Guid _lastTypingRoomId;
    private string _dismissedClipboardUrl = string.Empty;
    private bool _suppressSelectionCallback;
    private PickedMediaFile? _newGroupAvatarFile;
    private Guid? _preselectedPeerForNewGroup;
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
        Func<byte[], Task>? clipboardImageWriter = null)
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
        _onOpenMemberProfile = onOpenMemberProfile;
        _clipboardTextWriter = clipboardTextWriter;
        _clipboardImageWriter = clipboardImageWriter;
        _clipboardMediaProvider = clipboardMediaProvider;
        _captureScreenRequested = captureScreenRequested;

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
        this.AddMembersModal = new AddRoomMembersModalViewModel(
            _session,
            _loc,
            () => _cache.FindRoom(this.ActiveRoomId) is not null && this.IsGroupOrChannel,
            () => this.ActiveRoomId,
            () => this.Account.MemberId,
            () => _cache.ActiveMembers,
            async ct =>
            {
                IReadOnlyList<ConversationMemberItem> members = await this.ReloadActiveRoomMembersAsync(ct).ConfigureAwait(true);
                this.ActiveRoomMemberCountText = _loc.FormatMemberCount(members.Count);
            });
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
        this.PhotoViewer = new PhotoViewerViewModel(
            _loc,
            this.DownloadPhotoBytesForViewerAsync,
            this.TogglePhotoLikeAsync,
            this.SharePhotoFromViewer,
            this.CopyPhotoToClipboardAsync,
            this.SavePhotoFromViewerAsync);
        this.AttachConnection();
    }

    /// <summary>Updates the clipboard text provider used when <see cref="UserPreferences.SuggestClipboardLinks"/> is enabled.</summary>
    public void SetClipboardTextProvider(Func<Task<string?>>? provider) => _clipboardTextProvider = provider;

    /// <summary>Raised when the View should scroll the timeline to the bottom.</summary>
    public event Action? ScrollToBottomRequested;

    /// <summary>Raised when the View should scroll a specific timeline entry into view.</summary>
    public event Action<TimelineEntryViewModel>? ScrollToEntryRequested;

    /// <summary>Raised when the View should focus the composer input and move the caret to the end.</summary>
    public event Action? FocusComposerRequested;

    /// <summary>Raised when the View should open an external HTTP/HTTPS/mailto link in the system browser.</summary>
    public event Action<string>? OpenExternalUriRequested;

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Personal conversation label manager and sidebar multi-label filter controller for Internal Chat.</summary>
    public ConversationLabelManagerViewModel Labels { get; }

    /// <summary>Organization-shared label manager and sidebar multi-label filter controller for Omnichannel.</summary>
    public ConversationLabelManagerViewModel OmnichannelLabels { get; }

    /// <summary>Active label manager matching the current workspace section.</summary>
    public ConversationLabelManagerViewModel ActiveLabels
        => this.IsOmnichannelSection ? this.OmnichannelLabels : this.Labels;

    /// <summary>Multi-destination message forwarding / share modal controller.</summary>
    public ShareMessageModalViewModel ShareModal { get; }

    /// <summary>Tabbed Sticker &amp; Emoji picker controller for the composer.</summary>
    public ComposerEmojiPickerViewModel StickerEmojiPicker { get; }

    /// <summary>Create Poll modal controller.</summary>
    public CreatePollModalViewModel PollModal { get; }

    /// <summary>Quick-reply library: toolbar flyout list, search and create/edit/delete editor.</summary>
    public QuickReplyLibraryViewModel QuickReplyLibrary { get; }

    /// <summary>Add Members modal controller for the active group or channel.</summary>
    public AddRoomMembersModalViewModel AddMembersModal { get; }

    /// <summary>Intra-organization Contacts, Joined Groups, Friend Requests &amp; Group Invitations controller.</summary>
    public ContactsViewModel Contacts { get; }

    /// <summary>Queued images or files staged in the composer tray.</summary>
    public ObservableRangeList<PendingAttachmentItemViewModel> PendingAttachments { get; } = [];

    /// <summary>Colleagues available in the Send Contact Card modal.</summary>
    public ObservableRangeList<DirectoryMemberItemViewModel> ContactCardCandidates { get; } = [];

    /// <summary>Colleagues matching <see cref="NewDirectChatSearchQuery"/> inside the New Direct Chat modal.</summary>
    public ObservableRangeList<DirectoryMemberItemViewModel> DirectoryColleagues { get; } = [];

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

    /// <summary>Current workspace section (<see cref="WorkspaceSection.InternalChat"/>, <see cref="WorkspaceSection.Omnichannel"/>, <see cref="WorkspaceSection.Contacts"/>, or <see cref="WorkspaceSection.PersonalMe"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalChatSection))]
    [NotifyPropertyChangedFor(nameof(IsOmnichannelSection))]
    [NotifyPropertyChangedFor(nameof(IsContactsSection))]
    [NotifyPropertyChangedFor(nameof(IsPersonalMeSection))]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    [NotifyPropertyChangedFor(nameof(ActiveLabels))]
    public partial WorkspaceSection ActiveSection { get; set; } = WorkspaceSection.InternalChat;

    /// <summary>Active conversation filter pill.</summary>
    [ObservableProperty]
    public partial ConversationFilterKind ActiveFilter { get; set; } = ConversationFilterKind.All;

    /// <summary>Diacritic-insensitive room search query.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Currently selected sidebar conversation item.</summary>
    [ObservableProperty]
    public partial ConversationListItemViewModel? SelectedConversation { get; set; }

    /// <summary>Active room identifier.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRoom))]
    [NotifyPropertyChangedFor(nameof(ActiveOmnichannelStateText))]
    [NotifyCanExecuteChangedFor(nameof(SetOmnichannelStateOpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetOmnichannelStatePendingCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetOmnichannelStateResolvedCommand))]
    public partial Guid ActiveRoomId { get; set; }

    /// <summary>Active room title in the chat header.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ComposerWatermark))]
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
    [NotifyPropertyChangedFor(nameof(IsComposerVisible))]
    [NotifyPropertyChangedFor(nameof(ComposerWatermark))]
    [NotifyPropertyChangedFor(nameof(IsInternalNoteMode))]
    [NotifyPropertyChangedFor(nameof(SendButtonLabel))]
    [NotifyPropertyChangedFor(nameof(IsDirectRoom))]
    [NotifyPropertyChangedFor(nameof(DetailsHeaderTitle))]
    [NotifyPropertyChangedFor(nameof(CanAssignOmnichannelToSelf))]
    [NotifyPropertyChangedFor(nameof(IsSendBlocked))]
    [NotifyPropertyChangedFor(nameof(IsComposerInputEnabled))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    public partial bool IsOmnichannelRoom { get; set; }

    /// <summary>True when replies to the customer of the active omnichannel conversation cannot be sent right now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSendBlocked))]
    [NotifyPropertyChangedFor(nameof(IsComposerInputEnabled))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    public partial bool IsExternalSendUnavailable { get; set; }

    /// <summary>Channel badge code (<c>Z</c> or <c>M</c>) for the active omnichannel conversation.</summary>
    [ObservableProperty]
    public partial string ActiveRoomChannelBadge { get; set; } = string.Empty;

    /// <summary>True when the active omnichannel customer conversation has a linked Zalo identity.</summary>
    [ObservableProperty]
    public partial bool ActiveRoomHasZaloIdentity { get; set; }

    /// <summary>True when the active omnichannel customer conversation has a linked Facebook Messenger identity.</summary>
    [ObservableProperty]
    public partial bool ActiveRoomHasFacebookIdentity { get; set; }

    /// <summary>True when the active room is in audited read-only Oversee mode.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComposerVisible))]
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

    /// <summary>Composer input text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    public partial string ComposerText { get; set; } = string.Empty;

    /// <summary>Current omnichannel composer mode (<c>PublicReply</c> vs <c>InternalNote</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalNoteMode))]
    [NotifyPropertyChangedFor(nameof(ComposerWatermark))]
    [NotifyPropertyChangedFor(nameof(SendButtonLabel))]
    [NotifyPropertyChangedFor(nameof(IsSendBlocked))]
    [NotifyPropertyChangedFor(nameof(IsComposerInputEnabled))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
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

    /// <summary>True when the right contextual details drawer is open.</summary>
    [ObservableProperty]
    public partial bool IsDetailsPaneOpen { get; set; } = true;

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    [NotifyPropertyChangedFor(nameof(IsMobileToolsPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsMobileQuickRepliesPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsMobileStickerPanelVisible))]
    [NotifyPropertyChangedFor(nameof(HasDetailsBackButton))]
    [NotifyPropertyChangedFor(nameof(DetailsHeaderTitle))]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>True on narrow/mobile viewports when the timeline screen is pushed onto the stack.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsMobileConversationOpen { get; set; }

    /// <summary>True on narrow/mobile viewports when the full-screen room info screen is pushed over the timeline.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsMobileDetailsOpen { get; set; }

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

    /// <summary>Assigned agent label for the omnichannel details drawer.</summary>
    [ObservableProperty]
    public partial string DetailsAssignee { get; set; } = string.Empty;

    /// <summary>Customer handle for the omnichannel details drawer.</summary>
    [ObservableProperty]
    public partial string DetailsCustomerHandle { get; set; } = string.Empty;

    /// <summary>Linked Zalo/Messenger summary for the omnichannel details drawer.</summary>
    [ObservableProperty]
    public partial string DetailsLinkedChannels { get; set; } = string.Empty;

    /// <summary>24-hour Messenger reply window status.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessengerWindowStatus))]
    public partial string DetailsMessengerWindow { get; set; } = string.Empty;

    /// <summary>True when the Create Channel modal overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsCreateChannelOpen { get; set; }

    /// <summary>New group name in the Create Group modal.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmCreateGroup))]
    public partial string NewChannelName { get; set; } = string.Empty;

    /// <summary>New group description in the Create Group modal.</summary>
    [ObservableProperty]
    public partial string NewChannelTopic { get; set; } = string.Empty;

    /// <summary>Selected preview image bytes for the new group avatar.</summary>
    [ObservableProperty]
    public partial byte[]? NewGroupAvatarBytes { get; set; }

    /// <summary>Search filter for colleague selection inside the Create Group modal.</summary>
    [ObservableProperty]
    public partial string NewGroupMemberSearchQuery { get; set; } = string.Empty;

    /// <summary>True when the new group has a non-empty name.</summary>
    public bool CanConfirmCreateGroup => !string.IsNullOrWhiteSpace(this.NewChannelName);

    /// <summary>Filtered colleagues available to invite inside the Create Group modal.</summary>
    public ObservableRangeList<AddMemberCandidateViewModel> NewGroupMemberCandidates { get; } = [];

    /// <summary>True when the New 1-1 Direct Chat colleague picker modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsNewDirectChatOpen { get; set; }

    /// <summary>Search filter inside the New 1-1 Direct Chat modal.</summary>
    [ObservableProperty]
    public partial string NewDirectChatSearchQuery { get; set; } = string.Empty;

    /// <summary>True when no colleagues match <see cref="NewDirectChatSearchQuery"/>.</summary>
    [ObservableProperty]
    public partial bool HasNoDirectoryColleagues { get; set; }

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

    /// <summary>True when the Send Contact Card modal is open.</summary>
    [ObservableProperty]
    public partial bool IsSendContactOpen { get; set; }

    /// <summary>True when the quick Reminder/Note board modal is open.</summary>
    [ObservableProperty]
    public partial bool IsQuickBoardModalOpen { get; set; }

    /// <summary>True when the quick board modal is creating a reminder; false for note.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuickBoardModalTitle))]
    public partial bool IsQuickBoardReminder { get; set; }

    /// <summary>Title input for the quick Reminder/Note modal.</summary>
    [ObservableProperty]
    public partial string QuickBoardTitle { get; set; } = string.Empty;

    /// <summary>Content input for the quick Reminder/Note modal.</summary>
    [ObservableProperty]
    public partial string QuickBoardContent { get; set; } = string.Empty;

    /// <summary>Localized title for the quick Reminder/Note modal.</summary>
    public string QuickBoardModalTitle
        => this.IsQuickBoardReminder ? _loc.BoardQuickReminderTitle : _loc.BoardQuickNoteTitle;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.InternalChat"/>.</summary>
    public bool IsInternalChatSection => this.ActiveSection == WorkspaceSection.InternalChat;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Omnichannel"/>.</summary>
    public bool IsOmnichannelSection => this.ActiveSection == WorkspaceSection.Omnichannel;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.PersonalMe"/>.</summary>
    public bool IsPersonalMeSection => this.ActiveSection == WorkspaceSection.PersonalMe;

    /// <summary>True when the mobile bottom tab bar should be visible.</summary>
    public bool IsMobileBottomBarVisible
        => this.IsCompactLayout
           && (!this.IsMobileConversationOpen || this.IsContactsSection || this.IsPersonalMeSection)
           && !this.IsMobileDetailsOpen;

    /// <summary>True when the mobile 4x2 colorful tool grid below the composer should be visible.</summary>
    public bool IsMobileToolsPanelVisible => this.IsCompactLayout && this.IsMobileToolsOpen;

    /// <summary>True when the mobile inline quick-replies drawer should be visible.</summary>
    public bool IsMobileQuickRepliesPanelVisible => this.IsCompactLayout && this.IsMobileQuickRepliesOpen;

    /// <summary>True when the mobile inline sticker/emoji drawer should be visible.</summary>
    public bool IsMobileStickerPanelVisible => this.IsCompactLayout && this.IsMobileStickerOpen;

    /// <summary>Formatted badge text for Internal Chat unread messages.</summary>
    public string InternalUnreadBadgeText
        => this.InternalUnreadTotal > 5 ? "5+" : this.InternalUnreadTotal.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formatted badge text for Omnichannel unread messages.</summary>
    public string OmnichannelUnreadBadgeText
        => this.OmnichannelUnreadTotal > 5 ? "5+" : this.OmnichannelUnreadTotal.ToString(CultureInfo.InvariantCulture);

    /// <summary>Updates compact-layout mode and resets mobile-only overlays when returning to desktop width.</summary>
    public void SetCompactLayout(bool isCompact)
    {
        if (this.IsCompactLayout == isCompact)
        {
            return;
        }

        this.IsCompactLayout = isCompact;
        if (!isCompact)
        {
            this.IsMobileDetailsOpen = false;
            this.IsMobileToolsOpen = false;
            this.IsMobileQuickRepliesOpen = false;
            this.IsMobileStickerOpen = false;
            if (this.ActiveSection == WorkspaceSection.PersonalMe)
            {
                _ = this.SwitchSectionAsync(WorkspaceSection.InternalChat);
            }
        }
    }

    /// <summary>True when a room is selected.</summary>
    public bool HasSelectedRoom => this.ActiveRoomId != Guid.Empty;

    /// <summary>True when the composer should be visible (hidden in audited Oversee mode).</summary>
    public bool IsComposerVisible => this.HasSelectedRoom && !this.IsOverseeReadOnly;

    /// <summary>True when sending an omnichannel internal note.</summary>
    public bool IsInternalNoteMode => this.IsOmnichannelRoom && this.ActiveComposerMode == ComposerMode.InternalNote;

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
    public bool IsSendBlocked => this.IsOmnichannelRoom && this.IsExternalSendUnavailable && !this.IsInternalNoteMode;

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
    public bool CanSendMessage
        => this.IsComposerVisible && !this.IsSendBlocked && (!string.IsNullOrWhiteSpace(this.ComposerText) || this.PendingAttachments.Count > 0);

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
                : (this.IsOmnichannelRoom
                    ? _loc.Get("ComposerOmnichannelReplyPlaceholder")
                    : _loc.Format("ComposerPublicPlaceholder", this.ActiveRoomTitle).Trim()));

    /// <summary>Localized send button label.</summary>
    public string SendButtonLabel
        => this.IsInternalNoteMode
            ? _loc.Get("SaveNoteActionLabel")
            : _loc.Get("SendActionLabel");

    /// <summary>Localized audited Oversee banner text.</summary>
    public string OverseeBannerText => _loc.Get("OverseeBannerText");

    /// <summary>Applies live user preferences from <see cref="Settings.SettingsViewModel"/>.</summary>
    public void ApplyPreferences(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        bool onlineStatusChanged = this.ShowSelfOnlineStatus != preferences.ShowOnlineStatus;
        bool preloadChanged = _autoPreloadMediaOnSync != preferences.AutoPreloadMediaOnSync;
        bool suggestLinksEnabledNow = !_suggestClipboardLinks && preferences.SuggestClipboardLinks;

        this.SendOnEnter = preferences.SendOnEnter;
        this.UseConversationTintBackground = preferences.UseConversationTintBackground;
        this.ShowSelfOnlineStatus = preferences.ShowOnlineStatus;
        _autoRestoreDrafts = preferences.AutoRestoreDrafts;
        _sendReadReceipts = preferences.SendReadReceipts;
        _sendTypingIndicator = preferences.SendTypingIndicator;
        _autoPreloadMediaOnSync = preferences.AutoPreloadMediaOnSync;
        _suggestClipboardLinks = preferences.SuggestClipboardLinks;
        _enableMentionSuggestions = preferences.EnableMentionSuggestions;
        _enableQuickReplySuggestions = preferences.EnableQuickReplySuggestions;
        _enableEmojiShortcuts = preferences.EnableEmojiShortcuts;

        if (!_autoRestoreDrafts)
        {
            foreach (Guid draftRoomId in _draftStore.RoomIds.ToArray())
            {
                _ = _session.SaveDraftAsync(draftRoomId, null, CancellationToken.None);
            }

            _draftStore.ClearAll();
        }

        if (!_suggestClipboardLinks)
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
            this.RebuildDetailedMembers(_cache.ActiveMembers, this.CanManageActiveRoom);
        }

        if (preloadChanged)
        {
            ConversationRoomItem? activeRoom = _cache.FindRoom(this.ActiveRoomId);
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
            if (_autoRestoreDrafts)
            {
                IReadOnlyDictionary<Guid, RoomDraftState> drafts = await _session.LoadDraftsAsync(ct).ConfigureAwait(true);
                _draftStore.Load(drafts);
            }

            if (cachedRooms.Count == 0)
            {
                return false;
            }

            _cache.ReplaceMetadata(cachedRooms, _cache.QuickReplies);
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
        this.DrawerQuickReplies.ReplaceAll(replies);
        this.QuickReplyLibrary.Rebuild(replies);
        this.Labels.ApplyLabels(labels);
        this.OmnichannelLabels.ApplyLabels(omnichannelLabels);
        await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);

        this.RebuildFilterTabs();
        this.RefreshConversationList();
        this.NotifyOmnichannelLocaleChanged();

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
        Guid preferredRoomId = this.ActiveRoomId;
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
        if (this.ActiveRoomId != Guid.Empty && this.ActiveRoomId != roomId)
        {
            if (_lastSentTypingState)
            {
                _lastSentTypingState = false;
                this.IsShowingTypingIndicator = false;
                _ = _session.SendTypingAsync(this.ActiveRoomId, false, ct);
            }

            this.SaveActiveDraft();
        }

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return;
        }

        this.ActiveRoomId = roomId;
        this.ActiveRoomTitle = room.Title;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
        this.ActiveRoomColorIndex = room.AvatarColorIndex;
        this.ActiveRoomIsOnline = room.IsOnline;
        this.IsOmnichannelRoom = room.Section == WorkspaceSection.Omnichannel;
        this.ActiveRoomChannelBadge = room.ExternalChannel switch
        {
            ExternalChannelKind.ZaloPersonal => "Z",
            ExternalChannelKind.FacebookMessenger => "M",
            ExternalChannelKind.None or _ => string.Empty,
        };
        this.ActiveRoomHasZaloIdentity = room.ExternalChannel == ExternalChannelKind.ZaloPersonal
            || room.LinkedChannelsSummary.Contains("Zalo", StringComparison.OrdinalIgnoreCase);
        this.ActiveRoomHasFacebookIdentity = room.ExternalChannel == ExternalChannelKind.FacebookMessenger
            || room.LinkedChannelsSummary.Contains("Facebook", StringComparison.OrdinalIgnoreCase)
            || room.LinkedChannelsSummary.Contains("Messenger", StringComparison.OrdinalIgnoreCase);
        this.IsOverseeReadOnly = room.IsOverseeReadOnly;
        this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
        this.HasPinnedBanner = !string.IsNullOrWhiteSpace(room.PinnedMessagePreview);
        this.PinnedBannerText = room.PinnedMessagePreview ?? string.Empty;
        this.PinnedBannerMessageId = room.PinnedMessageId ?? Guid.Empty;
        this.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);

        this.DetailsAssignee = room.AssigneeName;
        this.DetailsCustomerHandle = room.CustomerHandle;
        this.DetailsLinkedChannels = room.LinkedChannelsSummary;
        this.DetailsMessengerWindow = room.MessengerWindowStatus;
        this.IsEditingCustomerInfo = false;
        this.IsCustomerHandleCopied = false;

        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
        this.IsMobileConversationOpen = true;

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
        this.RefreshActivePeerRelationship();

        if (!_cache.HasLoadedMessages(roomId))
        {
            // Cache-first: render what is on disk before any network call.
            IReadOnlyList<ChatMessageItem> cachedMessages = await _session.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(true);
            IReadOnlyList<ConversationMemberItem> cachedMembers = await _session.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(true);
            if (cachedMessages.Count > 0 && this.ActiveRoomId == roomId)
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
        if (this.ActiveRoomId != roomId)
        {
            return;
        }

        _cache.SetActiveMembers(members);

        this.RebuildTimeline(room);
        this.ScrollToBottomRequested?.Invoke();
        await this.RefreshRoomDetailsAsync(room, members, ct).ConfigureAwait(true);

        await this.MarkRoomReadIfNeededAsync(room, ct).ConfigureAwait(true);

        await this.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
    }

    private async Task MarkRoomReadIfNeededAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (room.UnreadCount <= 0 && room.MentionCount <= 0)
        {
            return;
        }

        if (_sendReadReceipts)
        {
            await _session.MarkReadAsync(room.RoomId, room.LastSeq, ct).ConfigureAwait(true);
        }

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
        _loc.LocaleChanged -= this.OnLocaleChanged;
        await _session.DisposeAsync().ConfigureAwait(true);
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
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null && room.Section != WorkspaceSection.Omnichannel)
        {
            this.RebuildQuickRoomLabelsFromManager(room);
        }

        this.RefreshConversationList();
    }

    private void OnOmnichannelLabelsOrFiltersChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null && room.Section == WorkspaceSection.Omnichannel)
        {
            this.RebuildQuickRoomLabelsFromManager(room);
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
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
        this.OnPropertyChanged(nameof(this.ComposerWatermark));
        this.OnPropertyChanged(nameof(this.SendButtonLabel));
        this.OnPropertyChanged(nameof(this.OverseeBannerText));
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));

        this.RebuildFilterTabs();
        this.RefreshConversationList();
        this.NotifyOmnichannelLocaleChanged();

        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null)
        {
            this.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);
            this.RebuildTimeline(room);
        }
    }
}

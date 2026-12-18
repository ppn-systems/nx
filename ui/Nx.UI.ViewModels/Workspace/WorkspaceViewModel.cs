// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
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
    private Guid _lastTypingRoomId;
    private string _dismissedClipboardUrl = string.Empty;
    private bool _suppressSelectionCallback;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="WorkspaceViewModel"/>.</summary>
    public WorkspaceViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider? time = null,
        Action? onBadgeCountsChanged = null,
        Func<Task<string?>>? clipboardTextProvider = null,
        Action<Guid, string, string>? onIncomingNotificationCandidate = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localization);

        _session = session;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time ?? TimeProvider.System;
        _onBadgeCountsChanged = onBadgeCountsChanged;
        _clipboardTextProvider = clipboardTextProvider;
        _onIncomingNotificationCandidate = onIncomingNotificationCandidate;

        _session.MessageReceived += this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated += this.OnSessionRoomReadStateUpdated;
        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>Updates the clipboard text provider used when <see cref="UserPreferences.SuggestClipboardLinks"/> is enabled.</summary>
    public void SetClipboardTextProvider(Func<Task<string?>>? provider) => _clipboardTextProvider = provider;

    /// <summary>Raised when the View should scroll the timeline to the bottom.</summary>
    public event Action? ScrollToBottomRequested;

    /// <summary>Raised when the View should scroll a specific timeline entry into view.</summary>
    public event Action<TimelineEntryViewModel>? ScrollToEntryRequested;

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Signed-in account and server descriptor for this scope.</summary>
    public ServerAccountDescriptor Account => _session.Account;

    /// <summary>Filtered conversations shown in the sidebar.</summary>
    public ObservableRangeList<ConversationListItemViewModel> Conversations { get; } = [];

    /// <summary>Filter pills shown above <see cref="Conversations"/>.</summary>
    public ObservableRangeList<FilterTabItemViewModel> FilterTabs { get; } = [];

    /// <summary>Chronological timeline rows (separators, system events, message bubbles).</summary>
    public ObservableRangeList<TimelineEntryViewModel> TimelineEntries { get; } = [];

    /// <summary>Members in the active room for the right details drawer.</summary>
    public ObservableRangeList<MemberListItemViewModel> ActiveRoomMembers { get; } = [];

    /// <summary>Quick replies shown in the omnichannel details drawer.</summary>
    public ObservableRangeList<QuickReplyTemplate> DrawerQuickReplies { get; } = [];

    /// <summary>Autocomplete suggestions for <c>@</c> mentions or <c>/</c> quick replies.</summary>
    public ObservableRangeList<ComposerSuggestionItemViewModel> Suggestions { get; } = [];

    /// <summary>Current workspace section (<see cref="WorkspaceSection.InternalChat"/> or <see cref="WorkspaceSection.Omnichannel"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalChatSection))]
    [NotifyPropertyChangedFor(nameof(IsOmnichannelSection))]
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
    public partial bool IsOmnichannelRoom { get; set; }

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

    /// <summary>True on narrow/mobile viewports when the timeline screen is pushed onto the stack.</summary>
    [ObservableProperty]
    public partial bool IsMobileConversationOpen { get; set; }

    /// <summary>Total unread count for Internal Chat section badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInternalUnread))]
    public partial int InternalUnreadTotal { get; set; }

    /// <summary>Total unread count for Omnichannel section badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelUnread))]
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

    /// <summary>Tags attached to the active omnichannel thread.</summary>
    public ObservableRangeList<string> DetailsTags { get; } = [];

    /// <summary>True when the Create Channel modal overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsCreateChannelOpen { get; set; }

    /// <summary>New channel name in the Create Channel modal.</summary>
    [ObservableProperty]
    public partial string NewChannelName { get; set; } = string.Empty;

    /// <summary>New channel topic in the Create Channel modal.</summary>
    [ObservableProperty]
    public partial string NewChannelTopic { get; set; } = string.Empty;

    /// <summary>Whether the new channel is invite-only private.</summary>
    [ObservableProperty]
    public partial bool NewChannelIsPrivate { get; set; }

    /// <summary>When <see langword="true"/>, Enter sends messages; when <see langword="false"/>, Ctrl+Enter sends.</summary>
    [ObservableProperty]
    public partial bool SendOnEnter { get; set; } = true;

    /// <summary>Whether to apply a subtle tint to the timeline background.</summary>
    [ObservableProperty]
    public partial bool UseConversationTintBackground { get; set; }

    /// <summary>Whether the signed-in user's online presence indicator is visible.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelfPresenceText))]
    public partial bool ShowSelfOnlineStatus { get; set; } = true;

    /// <summary>True when the composer is actively broadcasting a typing state.</summary>
    [ObservableProperty]
    public partial bool IsShowingTypingIndicator { get; set; }

    /// <summary>First HTTP/HTTPS URL detected on the clipboard when link suggestions are enabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestedClipboardLink))]
    public partial string SuggestedClipboardLink { get; set; } = string.Empty;

    /// <summary>Optional screenshot or image attachment queued in the composer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingAttachment))]
    [NotifyPropertyChangedFor(nameof(PendingAttachmentLabel))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    public partial ChatAttachmentPreview? PendingAttachment { get; set; }

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.InternalChat"/>.</summary>
    public bool IsInternalChatSection => this.ActiveSection == WorkspaceSection.InternalChat;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Omnichannel"/>.</summary>
    public bool IsOmnichannelSection => this.ActiveSection == WorkspaceSection.Omnichannel;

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

    /// <summary>True when the Send button can submit a message.</summary>
    public bool CanSendMessage
        => this.IsComposerVisible && (!string.IsNullOrWhiteSpace(this.ComposerText) || this.PendingAttachment is not null);

    /// <summary>Localized presence label for the signed-in account header.</summary>
    public string SelfPresenceText
        => this.ShowSelfOnlineStatus ? _loc.Get("PresenceOnline") : _loc.Get("PresenceHidden");

    /// <summary>Localized typing status banner text shown while typing indicator is active.</summary>
    public string TypingIndicatorText => _loc.Get("TypingIndicatorActiveLabel");

    /// <summary>True when a clipboard link suggestion bar should be displayed above the composer.</summary>
    public bool HasSuggestedClipboardLink => !string.IsNullOrEmpty(this.SuggestedClipboardLink);

    /// <summary>True when a captured screenshot is queued for sending.</summary>
    public bool HasPendingAttachment => this.PendingAttachment is not null;

    /// <summary>Formatted label describing the queued attachment.</summary>
    public string PendingAttachmentLabel
        => this.PendingAttachment is null
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"{this.PendingAttachment.FileName} ({this.PendingAttachment.FileSizeLabel})");

    /// <summary>Localized composer placeholder text.</summary>
    public string ComposerWatermark
        => this.IsInternalNoteMode
            ? _loc.Get("ComposerNotePlaceholder")
            : (this.IsOmnichannelRoom
                ? _loc.Get("ComposerOmnichannelReplyPlaceholder")
                : _loc.Format("ComposerPublicPlaceholder", this.ActiveRoomTitle).Trim());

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
            this.ActiveRoomMembers.ReplaceAll(ConversationSidebarFilter.BuildMemberViewModels(
                _cache.ActiveMembers,
                this.Account.MemberId,
                this.ShowSelfOnlineStatus));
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

    /// <summary>Loads rooms and quick replies for this isolated server scope.</summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ConversationRoomItem> rooms = await _session.LoadRoomsAsync(ct).ConfigureAwait(true);
        IReadOnlyList<QuickReplyTemplate> replies = await _session.LoadQuickRepliesAsync(ct).ConfigureAwait(true);

        _cache.ReplaceMetadata(rooms, replies);
        this.DrawerQuickReplies.ReplaceAll(replies);

        this.RebuildFilterTabs();
        this.RefreshConversationList();

        if (this.Conversations.Count > 0)
        {
            Guid preferredRoomId = this.ActiveRoomId;
            ConversationListItemViewModel? preferred = preferredRoomId != Guid.Empty
                ? this.FindConversationItem(preferredRoomId)
                : null;
            Guid targetRoomId = preferred?.RoomId ?? this.Conversations[0].RoomId;
            await this.SelectRoomAsync(targetRoomId, ct).ConfigureAwait(true);
        }
    }

    /// <summary>Clears cached room timelines and performs a fresh synchronization from the active session.</summary>
    public async Task SyncWorkspaceAsync(CancellationToken ct = default)
    {
        _cache.ClearMessages();
        await this.InitializeAsync(ct).ConfigureAwait(true);
    }

    /// <summary>Selects a room, saves outgoing drafts, loads messages, and restores the target draft.</summary>
    public async Task SelectRoomAsync(Guid roomId, CancellationToken ct = default)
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
        this.ActiveRoomTitle = room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel
            ? "#" + room.Title
            : room.Title;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
        this.ActiveRoomColorIndex = room.AvatarColorIndex;
        this.ActiveRoomIsOnline = room.IsOnline;
        this.IsOmnichannelRoom = room.Section == WorkspaceSection.Omnichannel;
        this.IsOverseeReadOnly = room.IsOverseeReadOnly;
        this.HasPinnedBanner = !string.IsNullOrWhiteSpace(room.PinnedMessagePreview);
        this.PinnedBannerText = room.PinnedMessagePreview ?? string.Empty;
        this.PinnedBannerMessageId = room.PinnedMessageId ?? Guid.Empty;
        this.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);

        this.DetailsAssignee = room.AssigneeName;
        this.DetailsCustomerHandle = room.CustomerHandle;
        this.DetailsLinkedChannels = room.LinkedChannelsSummary;
        this.DetailsMessengerWindow = room.MessengerWindowStatus;
        this.DetailsTags.ReplaceAll(room.Tags);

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

        if (!_cache.HasLoadedMessages(roomId))
        {
            IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
            _cache.SetRoomMessages(roomId, loaded);
        }

        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true);
        _cache.SetActiveMembers(members);
        this.ActiveRoomMembers.ReplaceAll(ConversationSidebarFilter.BuildMemberViewModels(
            members,
            this.Account.MemberId,
            this.ShowSelfOnlineStatus));

        this.RebuildTimeline(room);
        this.ScrollToBottomRequested?.Invoke();

        if (room.UnreadCount > 0 || room.MentionCount > 0)
        {
            if (_sendReadReceipts)
            {
                await _session.MarkReadAsync(roomId, room.LastSeq, ct).ConfigureAwait(true);
            }

            this.UpdateRoomReadStateLocal(roomId, room.LastSeq, 0);
        }

        await this.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.MessageReceived -= this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated -= this.OnSessionRoomReadStateUpdated;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        await _session.DisposeAsync().ConfigureAwait(true);
    }

    private void OnLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.ComposerWatermark));
        this.OnPropertyChanged(nameof(this.SendButtonLabel));
        this.OnPropertyChanged(nameof(this.OverseeBannerText));
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));
        this.OnPropertyChanged(nameof(this.SelfPresenceText));
        this.OnPropertyChanged(nameof(this.TypingIndicatorText));

        this.RebuildFilterTabs();
        this.RefreshConversationList();

        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null)
        {
            this.ActiveRoomSubtitle = ConversationSidebarFilter.FormatRoomSubtitle(room, _loc);
            this.RebuildTimeline(room);
        }
    }
}

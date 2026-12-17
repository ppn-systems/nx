// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    private readonly List<ConversationRoomItem> _allRooms = [];
    private readonly Dictionary<Guid, List<ChatMessageItem>> _roomMessages = [];
    private readonly Dictionary<Guid, RoomDraftState> _drafts = [];
    private readonly List<ConversationMemberItem> _activeMembers = [];
    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly List<Guid> _pendingMentionIds = [];
    private readonly HashSet<Guid> _manuallyLoadedAttachments = [];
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
            _drafts.Clear();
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

        if (onlineStatusChanged && _activeMembers.Count > 0)
        {
            this.ActiveRoomMembers.ReplaceAll(this.BuildMemberViewModels(_activeMembers));
        }

        if (preloadChanged)
        {
            ConversationRoomItem? activeRoom = _allRooms.Find(r => r.RoomId == this.ActiveRoomId);
            if (activeRoom is not null)
            {
                this.RebuildTimeline(activeRoom);
            }
        }
    }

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

    /// <summary>Loads rooms and quick replies for this isolated server scope.</summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ConversationRoomItem> rooms = await _session.LoadRoomsAsync(ct).ConfigureAwait(true);
        IReadOnlyList<QuickReplyTemplate> replies = await _session.LoadQuickRepliesAsync(ct).ConfigureAwait(true);

        _allRooms.Clear();
        _allRooms.AddRange(rooms);
        _quickReplies.Clear();
        _quickReplies.AddRange(replies);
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
        _roomMessages.Clear();
        await this.InitializeAsync(ct).ConfigureAwait(true);
    }

    /// <summary>Switches between Internal Chat and Omnichannel Inbox sections.</summary>
    [RelayCommand]
    private async Task SwitchSectionAsync(WorkspaceSection section)
    {
        if (this.ActiveSection == section)
        {
            return;
        }

        this.ActiveSection = section;
        this.ActiveFilter = ConversationFilterKind.All;
        this.RebuildFilterTabs();
        this.RefreshConversationList();

        if (this.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Selects a conversation by its sidebar item.</summary>
    [RelayCommand]
    private Task SelectConversationAsync(ConversationListItemViewModel? item)
        => item is null ? Task.CompletedTask : this.SelectRoomAsync(item.RoomId);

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

        ConversationRoomItem? room = _allRooms.Find(r => r.RoomId == roomId);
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
        this.ActiveRoomSubtitle = this.FormatRoomSubtitle(room);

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

        if (!_roomMessages.ContainsKey(roomId))
        {
            IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
            _roomMessages[roomId] = [.. loaded];
        }

        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true);
        _activeMembers.Clear();
        _activeMembers.AddRange(members);
        this.ActiveRoomMembers.ReplaceAll(this.BuildMemberViewModels(members));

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

    /// <summary>Sends the current composer text (or internal note) and clears the draft.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendMessageAsync(CancellationToken ct)
    {
        if (!this.CanSendMessage)
        {
            return;
        }

        ConversationRoomItem? room = _allRooms.Find(r => r.RoomId == this.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly)
        {
            return;
        }

        ChatAttachmentPreview? pendingAttachment = this.PendingAttachment;
        string normalizedBody = VietnameseTextFolder.NormalizeForSend(this.ComposerText);
        if (string.IsNullOrEmpty(normalizedBody))
        {
            if (pendingAttachment is null)
            {
                return;
            }

            normalizedBody = _loc.Format("CapturedImageDefaultBodyFormat", pendingAttachment.FileName);
        }

        if (_enableEmojiShortcuts)
        {
            normalizedBody = ExpandEmojiShortcuts(normalizedBody);
        }

        Guid clientMsgId = Guid.CreateVersion7();
        QuoteReplyPreview? quote = this.ActiveQuoteReply;
        bool isNote = this.IsInternalNoteMode;
        List<Guid> mentions = [.. _pendingMentionIds];

        this.ComposerText = string.Empty;
        this.PendingAttachment = null;
        this.ActiveQuoteReply = null;
        this.HasSuggestions = false;
        this.Suggestions.Clear();
        _pendingMentionIds.Clear();
        _ = _drafts.Remove(room.RoomId);

        ChatMessageItem sent = await _session
            .SendMessageAsync(room.RoomId, clientMsgId, normalizedBody, quote, isNote, mentions, ct)
            .ConfigureAwait(true);

        if (pendingAttachment is not null && sent.Attachment is null)
        {
            sent = sent with { Attachment = pendingAttachment };
        }

        this.AppendOrReplaceMessage(room.RoomId, sent);
        this.ScrollToBottomRequested?.Invoke();
    }

    /// <summary>Sets omnichannel composer mode to Public Customer Reply.</summary>
    [RelayCommand]
    private void SetPublicReplyMode() => this.ActiveComposerMode = ComposerMode.PublicReply;

    /// <summary>Sets omnichannel composer mode to Internal Agent Note.</summary>
    [RelayCommand]
    private void SetInternalNoteMode() => this.ActiveComposerMode = ComposerMode.InternalNote;

    /// <summary>Cancels the active inline quote-reply target.</summary>
    [RelayCommand]
    private void CancelQuoteReply() => this.ActiveQuoteReply = null;

    /// <summary>Scrolls to the bottom of the timeline and clears the floating pill.</summary>
    [RelayCommand]
    private async Task ScrollToBottomAsync()
    {
        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
        this.ScrollToBottomRequested?.Invoke();

        ConversationRoomItem? room = _allRooms.Find(r => r.RoomId == this.ActiveRoomId);
        if (room is not null && (room.UnreadCount > 0 || room.MentionCount > 0))
        {
            if (_sendReadReceipts)
            {
                await _session.MarkReadAsync(room.RoomId, room.LastSeq).ConfigureAwait(true);
            }

            this.UpdateRoomReadStateLocal(room.RoomId, room.LastSeq, 0);
        }
    }

    /// <summary>Attaches a captured screenshot preview to the active composer.</summary>
    public void AttachCapturedScreenshot(ChatAttachmentPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.PendingAttachment = preview;
    }

    /// <summary>Inspects the clipboard for an HTTP/HTTPS URL when <see cref="UserPreferences.SuggestClipboardLinks"/> is enabled.</summary>
    public async Task RefreshClipboardSuggestionAsync()
    {
        if (!_suggestClipboardLinks || !this.IsComposerVisible || _clipboardTextProvider is null)
        {
            this.SuggestedClipboardLink = string.Empty;
            return;
        }

        string? clipboardText = await _clipboardTextProvider().ConfigureAwait(true);
        string url = ExtractFirstHttpUrl(clipboardText);
        if (string.IsNullOrEmpty(url)
            || string.Equals(url, _dismissedClipboardUrl, StringComparison.Ordinal)
            || this.ComposerText.Contains(url, StringComparison.Ordinal))
        {
            this.SuggestedClipboardLink = string.Empty;
            return;
        }

        this.SuggestedClipboardLink = url;
    }

    /// <summary>Inserts the suggested clipboard link into the composer.</summary>
    [RelayCommand]
    private void InsertSuggestedClipboardLink()
    {
        if (string.IsNullOrEmpty(this.SuggestedClipboardLink) || !this.IsComposerVisible)
        {
            return;
        }

        string link = this.SuggestedClipboardLink;
        this.ComposerText = string.IsNullOrWhiteSpace(this.ComposerText)
            ? link + " "
            : this.ComposerText.TrimEnd() + " " + link + " ";
        this.SuggestedClipboardLink = string.Empty;
    }

    /// <summary>Dismisses the current clipboard link suggestion.</summary>
    [RelayCommand]
    private void DismissSuggestedClipboardLink()
    {
        _dismissedClipboardUrl = this.SuggestedClipboardLink;
        this.SuggestedClipboardLink = string.Empty;
    }

    /// <summary>Removes the queued screenshot attachment from the composer.</summary>
    [RelayCommand]
    private void ClearPendingAttachment() => this.PendingAttachment = null;

    /// <summary>Applies a selected <c>@</c> mention or <c>/</c> quick-reply suggestion into the composer.</summary>
    [RelayCommand]
    private void ApplySuggestion(ComposerSuggestionItemViewModel? suggestion)
    {
        if (suggestion is null)
        {
            return;
        }

        if (suggestion.Kind == ComposerSuggestionKind.QuickReply)
        {
            this.ComposerText = suggestion.ReplacementText;
        }
        else
        {
            int atIndex = this.ComposerText.LastIndexOf('@');
            string prefix = atIndex >= 0 ? this.ComposerText[..atIndex] : this.ComposerText;
            this.ComposerText = prefix + suggestion.ReplacementText + " ";
            if (suggestion.TargetMemberId is { } memberId && !_pendingMentionIds.Contains(memberId))
            {
                _pendingMentionIds.Add(memberId);
            }
        }

        this.HasSuggestions = false;
        this.Suggestions.Clear();
    }

    /// <summary>Inserts a quick-reply template from the omnichannel drawer into the composer for review.</summary>
    [RelayCommand]
    private void InsertQuickReply(QuickReplyTemplate? template)
    {
        if (template is null || !this.IsComposerVisible)
        {
            return;
        }

        this.ComposerText = template.Content;
    }

    /// <summary>Jumps to the pinned message in the active timeline.</summary>
    [RelayCommand]
    private void JumpToPinnedMessage()
    {
        if (this.PinnedBannerMessageId != Guid.Empty)
        {
            this.JumpToMessage(this.PinnedBannerMessageId);
        }
    }

    /// <summary>Toggles the right-hand contextual details drawer.</summary>
    [RelayCommand]
    private void ToggleDetailsPane() => this.IsDetailsPaneOpen = !this.IsDetailsPaneOpen;

    /// <summary>Navigates back to the conversation list on narrow/mobile layouts.</summary>
    [RelayCommand]
    private void BackToConversationList() => this.IsMobileConversationOpen = false;

    /// <summary>Opens the Create Channel modal overlay.</summary>
    [RelayCommand]
    private void OpenCreateChannel()
    {
        this.NewChannelName = string.Empty;
        this.NewChannelTopic = string.Empty;
        this.NewChannelIsPrivate = false;
        this.IsCreateChannelOpen = true;
    }

    /// <summary>Closes the Create Channel modal overlay.</summary>
    [RelayCommand]
    private void CloseCreateChannel() => this.IsCreateChannelOpen = false;

    /// <summary>Creates a new channel and navigates straight into it.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CreateChannelAsync(CancellationToken ct)
    {
        string trimmedName = (this.NewChannelName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return;
        }

        ConversationRoomItem created = await _session
            .CreateChannelAsync(trimmedName, (this.NewChannelTopic ?? string.Empty).Trim(), this.NewChannelIsPrivate, ct)
            .ConfigureAwait(true);

        _allRooms.Insert(0, created);
        this.IsCreateChannelOpen = false;
        this.ActiveSection = WorkspaceSection.InternalChat;
        this.ActiveFilter = ConversationFilterKind.All;
        this.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(created.RoomId, ct).ConfigureAwait(true);
    }

    /// <summary>Updates scroll bottom state from the View's <c>ScrollChanged</c> handler.</summary>
    public void UpdateScrollAtBottom(bool isAtBottom)
    {
        this.IsAtBottom = isAtBottom;
        if (isAtBottom && this.FloatingNewMessageCount > 0)
        {
            this.FloatingNewMessageCount = 0;
        }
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

    partial void OnSelectedConversationChanged(ConversationListItemViewModel? value)
    {
        if (_suppressSelectionCallback || value is null || value.RoomId == this.ActiveRoomId)
        {
            return;
        }

        Guid targetRoomId = value.RoomId;
        _dispatcher.Post(() =>
        {
            if (!_disposed && targetRoomId != this.ActiveRoomId)
            {
                _ = this.SelectRoomFromUIAsync(targetRoomId);
            }
        });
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

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.RefreshConversationList();
    }

    partial void OnComposerTextChanged(string value)
    {
        this.UpdateSuggestions(value);
        this.UpdateTypingState();
        if (!string.IsNullOrEmpty(this.SuggestedClipboardLink)
            && !string.IsNullOrEmpty(value)
            && value.Contains(this.SuggestedClipboardLink, StringComparison.Ordinal))
        {
            this.SuggestedClipboardLink = string.Empty;
        }
    }

    private void UpdateTypingState()
    {
        bool shouldBeTyping = _sendTypingIndicator
            && this.ActiveRoomId != Guid.Empty
            && this.IsComposerVisible
            && !string.IsNullOrWhiteSpace(this.ComposerText);

        this.IsShowingTypingIndicator = shouldBeTyping;
        if (_lastSentTypingState == shouldBeTyping && _lastTypingRoomId == this.ActiveRoomId)
        {
            return;
        }

        if (_lastSentTypingState && _lastTypingRoomId != Guid.Empty && _lastTypingRoomId != this.ActiveRoomId)
        {
            _ = _session.SendTypingAsync(_lastTypingRoomId, false);
        }

        if (this.ActiveRoomId != Guid.Empty && (shouldBeTyping || _lastSentTypingState))
        {
            _lastSentTypingState = shouldBeTyping;
            _lastTypingRoomId = this.ActiveRoomId;
            _ = _session.SendTypingAsync(this.ActiveRoomId, shouldBeTyping);
        }
        else
        {
            _lastSentTypingState = false;
            _lastTypingRoomId = this.ActiveRoomId;
        }
    }

    private void UpdateSuggestions(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            this.HasSuggestions = false;
            this.Suggestions.Clear();
            return;
        }

        if (_enableQuickReplySuggestions && this.IsOmnichannelRoom && text.StartsWith('/'))
        {
            string filter = text.Trim();
            List<ComposerSuggestionItemViewModel> matches = [];
            for (int i = 0; i < _quickReplies.Count; i++)
            {
                QuickReplyTemplate t = _quickReplies[i];
                if (VietnameseTextFolder.ContainsFolded(t.Shortcut, filter)
                    || VietnameseTextFolder.ContainsFolded(t.Title, filter))
                {
                    matches.Add(new ComposerSuggestionItemViewModel(
                        ComposerSuggestionKind.QuickReply,
                        t.Shortcut,
                        t.Title,
                        t.Content,
                        t.Content));
                }
            }

            this.Suggestions.ReplaceAll(matches);
            this.HasSuggestions = matches.Count > 0;
            return;
        }

        int atIdx = _enableMentionSuggestions ? text.LastIndexOf('@') : -1;
        if (atIdx >= 0 && (atIdx == 0 || char.IsWhiteSpace(text[atIdx - 1])))
        {
            string query = text[(atIdx + 1)..];
            if (!query.Contains('\n', StringComparison.Ordinal))
            {
                List<ComposerSuggestionItemViewModel> mentionMatches = [];
                for (int i = 0; i < _activeMembers.Count; i++)
                {
                    ConversationMemberItem m = _activeMembers[i];
                    if (VietnameseTextFolder.ContainsFolded(m.DisplayName, query))
                    {
                        mentionMatches.Add(new ComposerSuggestionItemViewModel(
                            ComposerSuggestionKind.Mention,
                            "@",
                            m.DisplayName,
                            m.RoleLabel,
                            "@" + m.DisplayName,
                            m.MemberId));
                    }
                }

                this.Suggestions.ReplaceAll(mentionMatches);
                this.HasSuggestions = mentionMatches.Count > 0;
                return;
            }
        }

        this.HasSuggestions = false;
        this.Suggestions.Clear();
    }

    private void SaveActiveDraft()
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        if (!_autoRestoreDrafts)
        {
            _ = _drafts.Remove(this.ActiveRoomId);
            return;
        }

        bool hasText = !string.IsNullOrWhiteSpace(this.ComposerText);
        if (!hasText && this.ActiveQuoteReply is null && this.ActiveComposerMode == ComposerMode.PublicReply)
        {
            _ = _drafts.Remove(this.ActiveRoomId);
        }
        else
        {
            _drafts[this.ActiveRoomId] = new RoomDraftState(
                this.ComposerText,
                this.ActiveQuoteReply,
                this.ActiveComposerMode);
        }

        this.RefreshConversationList();
    }

    private void RestoreDraftForRoom(Guid roomId)
    {
        if (_autoRestoreDrafts && _drafts.TryGetValue(roomId, out RoomDraftState? draft))
        {
            this.ComposerText = draft.Text;
            this.ActiveQuoteReply = draft.QuoteReply;
            this.ActiveComposerMode = draft.Mode;
        }
        else
        {
            this.ComposerText = string.Empty;
            this.ActiveQuoteReply = null;
            this.ActiveComposerMode = ComposerMode.PublicReply;
        }

        this.HasSuggestions = false;
        this.Suggestions.Clear();
        _pendingMentionIds.Clear();
    }

    private void RebuildFilterTabs()
    {
        List<FilterTabItemViewModel> tabs = this.ActiveSection == WorkspaceSection.InternalChat
            ?
            [
                new FilterTabItemViewModel(ConversationFilterKind.All, _loc.Get("FilterAll"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Unread, _loc.Get("FilterUnread"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Mentions, _loc.Get("FilterMentions"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Channels, _loc.Get("FilterChannels"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Direct, _loc.Get("FilterDirect"), this.SelectFilter),
            ]
            :
            [
                new FilterTabItemViewModel(ConversationFilterKind.All, _loc.Get("FilterAll"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Unread, _loc.Get("FilterUnread"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Zalo, _loc.Get("FilterZalo"), this.SelectFilter),
                new FilterTabItemViewModel(ConversationFilterKind.Messenger, _loc.Get("FilterMessenger"), this.SelectFilter),
            ];

        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].IsSelected = tabs[i].Kind == this.ActiveFilter;
        }

        this.FilterTabs.ReplaceAll(tabs);
    }

    private void SelectFilter(ConversationFilterKind kind)
    {
        this.ActiveFilter = kind;
        foreach (FilterTabItemViewModel tab in this.FilterTabs)
        {
            tab.IsSelected = tab.Kind == kind;
        }

        this.RefreshConversationList();
    }

    private void RefreshConversationList()
    {
        DateTimeOffset now = _time.GetUtcNow();
        int internalUnread = 0;
        int omniUnread = 0;
        int priorityBadges = 0;
        bool plainUnread = false;

        List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms = [];
        for (int i = 0; i < _allRooms.Count; i++)
        {
            ConversationRoomItem r = _allRooms[i];
            if (r.Section == WorkspaceSection.InternalChat)
            {
                internalUnread += r.UnreadCount;
                priorityBadges += r.MentionCount + (r.Kind == ConversationKind.Direct ? r.UnreadCount : 0);
                if (r.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel && r.UnreadCount > 0)
                {
                    plainUnread = true;
                }
            }
            else
            {
                omniUnread += r.UnreadCount;
                priorityBadges += r.UnreadCount;
            }

            if (r.Section != this.ActiveSection)
            {
                continue;
            }

            if (!this.MatchesFilter(r))
            {
                continue;
            }

            if (!VietnameseTextFolder.ContainsFolded(r.Title, this.SearchQuery)
                && !VietnameseTextFolder.ContainsFolded(r.LastMessagePreview, this.SearchQuery))
            {
                continue;
            }

            string draftSnippet = _drafts.TryGetValue(r.RoomId, out RoomDraftState? draft) && !string.IsNullOrWhiteSpace(draft.Text)
                ? draft.Text.Trim()
                : string.Empty;

            visibleRooms.Add((r, RelativeTimeFormatter.FormatShort(r.LastActivityAtUtc, now, _loc), draftSnippet));
        }

        this.InternalUnreadTotal = internalUnread;
        this.OmnichannelUnreadTotal = omniUnread;
        this.ScopePriorityBadgeCount = priorityBadges;
        this.ScopeHasPlainUnread = plainUnread;

        bool sameSequence = this.Conversations.Count == visibleRooms.Count;
        if (sameSequence)
        {
            for (int i = 0; i < visibleRooms.Count; i++)
            {
                if (this.Conversations[i].RoomId != visibleRooms[i].Room.RoomId)
                {
                    sameSequence = false;
                    break;
                }
            }
        }

        if (sameSequence)
        {
            for (int i = 0; i < visibleRooms.Count; i++)
            {
                (ConversationRoomItem r, string timestampText, string draftSnippet) = visibleRooms[i];
                this.Conversations[i].UpdateInPlace(
                    timestampText,
                    r.LastMessageSenderPrefix,
                    r.LastMessagePreview,
                    draftSnippet,
                    r.UnreadCount,
                    r.MentionCount,
                    r.RoomId == this.ActiveRoomId);
            }
        }
        else
        {
            List<ConversationListItemViewModel> items = new(visibleRooms.Count);
            for (int i = 0; i < visibleRooms.Count; i++)
            {
                (ConversationRoomItem r, string timestampText, string draftSnippet) = visibleRooms[i];
                items.Add(new ConversationListItemViewModel(
                    r.RoomId,
                    r.Section,
                    r.Kind,
                    r.ExternalChannel,
                    r.Title,
                    VietnameseTextFolder.ExtractInitials(r.Title),
                    r.AvatarColorIndex,
                    r.IsOnline,
                    r.IsPinned,
                    r.IsMuted,
                    r.IsOverseeReadOnly,
                    timestampText,
                    r.LastMessageSenderPrefix,
                    r.LastMessagePreview,
                    draftSnippet,
                    r.UnreadCount,
                    r.MentionCount)
                {
                    IsSelected = r.RoomId == this.ActiveRoomId,
                });
            }

            _suppressSelectionCallback = true;
            try
            {
                this.Conversations.ReplaceAll(items);
                this.SelectedConversation = this.FindConversationItem(this.ActiveRoomId);
            }
            finally
            {
                _suppressSelectionCallback = false;
            }
        }

        _onBadgeCountsChanged?.Invoke();
    }

    private ConversationListItemViewModel? FindConversationItem(Guid roomId)
    {
        for (int i = 0; i < this.Conversations.Count; i++)
        {
            if (this.Conversations[i].RoomId == roomId)
            {
                return this.Conversations[i];
            }
        }

        return null;
    }

    private bool MatchesFilter(ConversationRoomItem room)
        => this.ActiveFilter switch
        {
            ConversationFilterKind.All => true,
            ConversationFilterKind.Unread => room.UnreadCount > 0 || room.MentionCount > 0,
            ConversationFilterKind.Mentions => room.MentionCount > 0,
            ConversationFilterKind.Channels => room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel,
            ConversationFilterKind.Direct => room.Kind == ConversationKind.Direct,
            ConversationFilterKind.Zalo => room.ExternalChannel == ExternalChannelKind.ZaloPersonal,
            ConversationFilterKind.Messenger => room.ExternalChannel == ExternalChannelKind.FacebookMessenger,
            _ => true,
        };

    private void RebuildTimeline(ConversationRoomItem room)
    {
        if (!_roomMessages.TryGetValue(room.RoomId, out List<ChatMessageItem>? messages))
        {
            this.TimelineEntries.Clear();
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        bool isChannelOrOmni = room.Kind != ConversationKind.Direct;
        List<TimelineEntryViewModel> entries = [];
        DateTime? lastDate = null;
        bool unreadInserted = false;

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            DateTime msgLocalDate = msg.CreatedAtUtc.ToLocalTime().Date;

            if (lastDate != msgLocalDate)
            {
                lastDate = msgLocalDate;
                entries.Add(new DateSeparatorEntryViewModel(
                    string.Create(CultureInfo.InvariantCulture, $"date-{msgLocalDate:yyyyMMdd}"),
                    RelativeTimeFormatter.FormatDateHeader(msg.CreatedAtUtc, now, _loc)));
            }

            if (!unreadInserted && room.UnreadCount > 0 && msg.RoomSeq > room.LastReadSeq && !msg.IsMine)
            {
                unreadInserted = true;
                entries.Add(new UnreadDividerEntryViewModel(
                    "unread-divider",
                    _loc.Get("UnreadMessagesDivider")));
            }

            if (msg.IsSystem)
            {
                entries.Add(new SystemEventEntryViewModel(
                    msg.MessageId.ToString("N"),
                    msg.Body,
                    RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc)));
                continue;
            }

            bool isContinuation = false;
            if (i > 0)
            {
                ChatMessageItem prev = messages[i - 1];
                isContinuation = !prev.IsSystem
                    && prev.SenderId == msg.SenderId
                    && prev.IsInternalNote == msg.IsInternalNote
                    && prev.CreatedAtUtc.ToLocalTime().Date == msgLocalDate
                    && (msg.CreatedAtUtc - prev.CreatedAtUtc).TotalMinutes <= 5.0;
            }

            bool isLastInGroup = true;
            if (i + 1 < messages.Count)
            {
                ChatMessageItem next = messages[i + 1];
                isLastInGroup = next.IsSystem
                    || next.SenderId != msg.SenderId
                    || next.IsInternalNote != msg.IsInternalNote
                    || next.CreatedAtUtc.ToLocalTime().Date != msgLocalDate
                    || (next.CreatedAtUtc - msg.CreatedAtUtc).TotalMinutes > 5.0;
            }

            bool showSenderHeader = !msg.IsMine && !isContinuation && (isChannelOrOmni || msg.IsInternalNote);
            bool showAvatar = !msg.IsMine && !msg.IsInternalNote && isLastInGroup;
            bool showAvatarSpacer = !msg.IsMine && !msg.IsInternalNote && !isLastInGroup;

            string clock = RelativeTimeFormatter.FormatClock(msg.CreatedAtUtc);
            string deliveryGlyph = msg.IsMine
                ? msg.DeliveryState switch
                {
                    MessageDeliveryState.Sending => "…",
                    MessageDeliveryState.Sent => "✓",
                    MessageDeliveryState.Seen => "✓✓",
                    MessageDeliveryState.Failed => "!",
                    _ => "✓",
                }
                : string.Empty;

            List<ReactionChipViewModel> reactionVms = new(msg.Reactions.Count);
            for (int rIdx = 0; rIdx < msg.Reactions.Count; rIdx++)
            {
                ReactionSummaryItem r = msg.Reactions[rIdx];
                string capturedEmoji = r.Emoji;
                Guid capturedMsgId = msg.MessageId;
                Guid capturedRoomId = room.RoomId;
                reactionVms.Add(new ReactionChipViewModel(
                    r.Emoji,
                    r.Count,
                    r.ReactedByMe,
                    new AsyncRelayCommand(() => this.ToggleReactionCoreAsync(capturedRoomId, capturedMsgId, capturedEmoji))));
            }

            string recalledShort = _loc.Get("MessageRecalledShort");
            string accessibleSummary = string.Create(
                CultureInfo.InvariantCulture,
                $"{msg.SenderName}, {clock}, {(msg.IsRecalled ? recalledShort : msg.Body)}");

            Guid msgIdForActions = msg.MessageId;
            string senderForReply = msg.SenderName;
            string bodyForReply = msg.IsRecalled ? recalledShort : msg.Body;
            Guid quoteTarget = msg.QuoteReply?.TargetMessageId ?? Guid.Empty;
            bool isPreviewLoaded = msg.Attachment is not null
                && (_autoPreloadMediaOnSync || _manuallyLoadedAttachments.Contains(msg.MessageId));

            entries.Add(new MessageEntryViewModel(
                msg.MessageId.ToString("N"),
                msg.MessageId,
                msg.RoomSeq,
                msg.IsMine,
                msg.IsInternalNote,
                showSenderHeader,
                showAvatar,
                showAvatarSpacer,
                isContinuation,
                msg.SenderName,
                VietnameseTextFolder.ExtractInitials(msg.SenderName),
                msg.SenderColorIndex,
                msg.Body,
                msg.IsRecalled,
                _loc.Get("MessageRecalledTombstone"),
                msg.QuoteReply is not null,
                msg.QuoteReply?.AuthorName ?? string.Empty,
                msg.QuoteReply?.Snippet ?? string.Empty,
                quoteTarget,
                reactionVms,
                clock,
                msg.IsEdited,
                _loc.Get("MessageEditedLabel"),
                deliveryGlyph,
                msg.MentionsMe,
                accessibleSummary,
                _loc.Get("ReplyActionLabel"),
                _loc.Get("QuoteReplyTooltip"),
                _loc.Get("QuickReactHeartAccessibleName"),
                _loc.Get("InternalNoteCardPrefix"),
                new RelayCommand(() => this.StartQuoteReply(msgIdForActions, senderForReply, bodyForReply)),
                new RelayCommand(() => this.JumpToMessage(quoteTarget)),
                new AsyncRelayCommand<string>(emoji => string.IsNullOrEmpty(emoji)
                    ? Task.CompletedTask
                    : this.ToggleReactionCoreAsync(room.RoomId, msgIdForActions, emoji)),
                msg.Attachment,
                isPreviewLoaded,
                _loc.Get("AttachmentLoadPreviewButton"),
                _loc.Get("AttachmentImageBadge"),
                () => _ = _manuallyLoadedAttachments.Add(msgIdForActions)));
        }

        this.TimelineEntries.ReplaceAll(entries);
    }

    private void StartQuoteReply(Guid messageId, string authorName, string body)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        string snippet = body.Length > 80 ? body[..80] + "…" : body;
        this.ActiveQuoteReply = new QuoteReplyPreview(messageId, authorName, snippet);
    }

    private void JumpToMessage(Guid targetMessageId)
    {
        if (targetMessageId == Guid.Empty)
        {
            return;
        }

        for (int i = 0; i < this.TimelineEntries.Count; i++)
        {
            if (this.TimelineEntries[i] is MessageEntryViewModel msg && msg.MessageId == targetMessageId)
            {
                msg.IsHighlighted = true;
                this.ScrollToEntryRequested?.Invoke(msg);
                break;
            }
        }
    }

    private async Task ToggleReactionCoreAsync(Guid roomId, Guid messageId, string emoji)
    {
        IReadOnlyList<ReactionSummaryItem> updated = await _session
            .ToggleReactionAsync(roomId, messageId, emoji)
            .ConfigureAwait(true);

        if (_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].MessageId == messageId)
                {
                    list[i] = list[i] with { Reactions = updated };
                    break;
                }
            }
        }

        ConversationRoomItem? room = _allRooms.Find(r => r.RoomId == roomId);
        if (room is not null && this.ActiveRoomId == roomId)
        {
            this.RebuildTimeline(room);
        }
    }

    private void AppendOrReplaceMessage(Guid roomId, ChatMessageItem message)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            list = [];
            _roomMessages[roomId] = list;
        }

        int existingIdx = list.FindIndex(m =>
            m.MessageId == message.MessageId
            || (message.ClientMessageId != Guid.Empty && m.ClientMessageId == message.ClientMessageId));

        if (existingIdx >= 0)
        {
            list[existingIdx] = message;
        }
        else
        {
            list.Add(message);
        }

        int roomIdx = _allRooms.FindIndex(r => r.RoomId == roomId);
        string roomTitle = string.Empty;
        bool isRoomMuted = false;
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _allRooms[roomIdx];
            roomTitle = room.Title;
            isRoomMuted = room.IsMuted;
            bool incrementUnread = !message.IsMine && (this.ActiveRoomId != roomId || !this.IsAtBottom);
            _allRooms[roomIdx] = room with
            {
                LastSeq = Math.Max(room.LastSeq, message.RoomSeq),
                LastReadSeq = this.ActiveRoomId == roomId && this.IsAtBottom ? Math.Max(room.LastReadSeq, message.RoomSeq) : room.LastReadSeq,
                UnreadCount = incrementUnread ? room.UnreadCount + 1 : room.UnreadCount,
                LastMessageSenderPrefix = message.IsInternalNote
                    ? _loc.Get("PreviewInternalNotePrefix")
                    : (message.IsMine ? _loc.Get("PreviewSelfPrefix") : message.SenderName + ": "),
                LastMessagePreview = message.Body,
                LastActivityAtUtc = message.CreatedAtUtc,
            };
        }

        this.RefreshConversationList();

        if (existingIdx < 0 && !message.IsMine && !isRoomMuted)
        {
            _onIncomingNotificationCandidate?.Invoke(roomId, roomTitle, message.SenderName);
        }

        if (this.ActiveRoomId == roomId)
        {
            ConversationRoomItem? updatedRoom = _allRooms.Find(r => r.RoomId == roomId);
            if (updatedRoom is not null)
            {
                this.RebuildTimeline(updatedRoom);
                if (this.IsAtBottom)
                {
                    this.ScrollToBottomRequested?.Invoke();
                }
                else if (!message.IsMine)
                {
                    this.FloatingNewMessageCount++;
                }
            }
        }
    }

    private void UpdateRoomReadStateLocal(Guid roomId, long lastReadSeq, int mentionCount)
    {
        int idx = _allRooms.FindIndex(r => r.RoomId == roomId);
        if (idx >= 0)
        {
            ConversationRoomItem r = _allRooms[idx];
            _allRooms[idx] = r with
            {
                LastReadSeq = Math.Max(r.LastReadSeq, lastReadSeq),
                UnreadCount = lastReadSeq >= r.LastSeq ? 0 : r.UnreadCount,
                MentionCount = mentionCount,
            };
            this.RefreshConversationList();
        }
    }

    private void OnSessionMessageReceived(ChatMessageItem message)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.AppendOrReplaceMessage(message.RoomId, message);
            }
        });

    private void OnSessionRoomReadStateUpdated(Guid roomId, long lastReadSeq, int mentionCount)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.UpdateRoomReadStateLocal(roomId, lastReadSeq, mentionCount);
            }
        });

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

        ConversationRoomItem? room = _allRooms.Find(r => r.RoomId == this.ActiveRoomId);
        if (room is not null)
        {
            this.ActiveRoomSubtitle = this.FormatRoomSubtitle(room);
            this.RebuildTimeline(room);
        }
    }

    private string FormatRoomSubtitle(ConversationRoomItem room)
    {
        if (room.IsOverseeReadOnly)
        {
            return _loc.Get("OverseeRoomSubtitle");
        }

        if (room.Kind == ConversationKind.Direct)
        {
            return room.IsOnline
                ? _loc.Get("PresenceOnline")
                : _loc.Get("PresenceOffline");
        }

        if (room.Section == WorkspaceSection.Omnichannel)
        {
            return room.Topic;
        }

        return string.IsNullOrWhiteSpace(room.Topic)
            ? _loc.FormatMemberCount(room.MemberCount)
            : string.Create(CultureInfo.InvariantCulture, $"{_loc.FormatMemberCount(room.MemberCount)} · {room.Topic}");
    }

    private List<MemberListItemViewModel> BuildMemberViewModels(IReadOnlyList<ConversationMemberItem> members)
    {
        List<MemberListItemViewModel> list = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            ConversationMemberItem m = members[i];
            bool isOnline = m.MemberId == this.Account.MemberId
                ? this.ShowSelfOnlineStatus && m.IsOnline
                : m.IsOnline;
            list.Add(new MemberListItemViewModel(
                m.MemberId,
                m.DisplayName,
                VietnameseTextFolder.ExtractInitials(m.DisplayName),
                m.AvatarColorIndex,
                m.RoleLabel,
                isOnline));
        }

        return list;
    }

    private static string ExtractFirstHttpUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string[] tokens = raw.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            string candidate = tokens[i].Trim().TrimEnd('.', ',', ';', ')', ']', '"', '\'');
            if ((candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                && Uri.TryCreate(candidate, UriKind.Absolute, out Uri? parsed)
                && !string.IsNullOrWhiteSpace(parsed.Host))
            {
                return candidate;
            }
        }

        return string.Empty;
    }

    private static string ExpandEmojiShortcuts(string text)
        => text
            .Replace("<3", "❤️", StringComparison.Ordinal)
            .Replace(":)", "😊", StringComparison.Ordinal)
            .Replace(":D", "😄", StringComparison.Ordinal);
}

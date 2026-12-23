// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The composer of the open room: the text and its IME preedit, the draft, the mode, the quote reply and sending.
/// Its parts are bound to on their own.
/// </summary>
public sealed partial class MessageComposerViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly RoomDraftStore _draftStore;
    private readonly IOmnichannelActions _omnichannel;

    internal MessageComposerViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        LocalizationService loc,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        RoomDraftStore draftStore,
        IOmnichannelActions omnichannel,
        IFilePickerService filePickerService,
        Func<Task<string?>>? clipboardTextProvider,
        Func<Task<IReadOnlyList<PickedMediaFile>>>? clipboardMediaProvider,
        Func<bool, Task>? captureScreenRequested)
    {
        _session = session;
        _cache = cache;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _room = room;
        _preferences = preferences;
        _draftStore = draftStore;
        _omnichannel = omnichannel;

        this.Panels = new ComposerPanelsViewModel(() => _navigation.IsCompactLayout);
        this.Formatting = new ComposerFormattingViewModel(
            () => this.ComposerText,
            text => this.ComposerText = text,
            () => this.Panels.IsMobileToolsOpen = false);
        this.ClipboardLink = new ClipboardLinkSuggestionViewModel(
            clipboardTextProvider,
            () => _preferences.Current.SuggestClipboardLinks,
            () => this.IsComposerVisible,
            () => this.ComposerText,
            text => this.ComposerText = text);
        this.Typing = new ComposerTypingSignal(_room.Presence.SendTyping);
        this.Attachments = new ComposerAttachmentTrayViewModel(
            _cache,
            _loc,
            _preferences,
            _draftStore,
            _omnichannel,
            filePickerService,
            clipboardMediaProvider,
            captureScreenRequested,
            () => this.IsComposerVisible,
            () => this.ActiveComposerMode,
            _time);
        this.Autocomplete = new ComposerAutocompleteViewModel(
            _session,
            _cache,
            _loc,
            _room,
            _preferences,
            () => this.ComposerText,
            text => this.ComposerText = text,
            this.ApplyChannelMention,
            () => this.IsChannelMentionComposerState);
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
            () => _omnichannel.Permissions.CanHandle,
            () => _omnichannel.Permissions.CanManageSharedQuickReplies,
            () => _omnichannel.ClearError(OmnichannelAction.QuickReplySave, Guid.Empty),
            status => _omnichannel.Fail(OmnichannelAction.QuickReplySave, Guid.Empty, status),
            () => _omnichannel.ClearError(OmnichannelAction.QuickReplyDelete, Guid.Empty),
            status => _omnichannel.Fail(OmnichannelAction.QuickReplyDelete, Guid.Empty, status));
        this.QuickBoardModal = new QuickBoardModalViewModel(
            _session,
            _loc,
            _time,
            _room,
            () => this.IsComposerVisible,
            () => this.Panels.IsMobileToolsOpen = false,
            roomId => _room.Board.ReloadAsync(roomId),
            this.SendPlainMessageDirectAsync);
        this.SendContactModal = new SendContactModalViewModel(
            _session,
            _loc,
            () => this.IsComposerVisible,
            () => this.Panels.IsMobileToolsOpen = false,
            this.SendPlainMessageDirectAsync);
        this.Attachments.Changed += this.OnAttachmentsChanged;
        this.Formatting.PropertyChanged += this.OnFormattingPropertyChanged;
        room.PropertyChanged += this.OnRoomPropertyChanged;
        room.ReplyWindow.PropertyChanged += this.OnReplyWindowPropertyChanged;
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
    }

    /// <summary>Raised for each message the composer handed to the server.</summary>
    public event Action<Guid, ChatMessageItem>? MessageSent;

    /// <summary>Raised when a send finished, so the reader follows it.</summary>
    public event Action? SendCompleted;

    /// <summary>Raised when a saved draft changes a sidebar row.</summary>
    public event Action? ListInvalidated;

    /// <summary>Raised when the View should focus the composer input and move the caret to the end.</summary>
    public event Action? FocusComposerRequested;

    /// <summary>The attachments waiting to be sent.</summary>
    public ComposerAttachmentTrayViewModel Attachments { get; }

    /// <summary>Suggestions and mentions.</summary>
    public ComposerAutocompleteViewModel Autocomplete { get; }

    /// <summary>The rich text formatting bar.</summary>
    public ComposerFormattingViewModel Formatting { get; }

    /// <summary>The panels below the composer in the compact layout.</summary>
    public ComposerPanelsViewModel Panels { get; }

    /// <summary>The link offered from the clipboard.</summary>
    public ClipboardLinkSuggestionViewModel ClipboardLink { get; }

    /// <summary>The typing state told to the open room.</summary>
    public ComposerTypingSignal Typing { get; }

    /// <summary>Tabbed Sticker &amp; Emoji picker controller for the composer.</summary>
    public ComposerEmojiPickerViewModel StickerEmojiPicker { get; }

    /// <summary>Create Poll modal controller.</summary>
    public CreatePollModalViewModel PollModal { get; }

    /// <summary>Quick-reply library: toolbar flyout list, search and create/edit/delete editor.</summary>
    public QuickReplyLibraryViewModel QuickReplyLibrary { get; }

    /// <summary>Caret index in <see cref="ComposerText"/> as pushed by the view; <see cref="int.MaxValue"/> means end of text.</summary>
    public int ComposerCaretIndex { get; set; } = int.MaxValue;

    private bool IsChannelMentionComposerState
        => _room.IsOmnichannelRoom
            && !this.IsInternalNoteMode
            && this.ActiveQuoteReply is null
            && !this.Attachments.HasPendingAttachment
            && !this.IsSendBlocked;

    /// <summary>Quick Reminder/Note composer-tool modal.</summary>
    public QuickBoardModalViewModel QuickBoardModal { get; }

    /// <summary>Send Contact Card composer-tool modal.</summary>
    public SendContactModalViewModel SendContactModal { get; }

    /// <summary>Composer input text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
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
    [NotifyPropertyChangedFor(nameof(SendUnavailableText))]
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

    /// <summary>When <see langword="true"/>, Enter sends messages; when <see langword="false"/>, Ctrl+Enter sends.</summary>
    [ObservableProperty]
    public partial bool SendOnEnter { get; set; } = true;

    /// <summary>True when the composer should be visible (hidden in audited Oversee mode).</summary>
    public bool IsComposerVisible => _room.HasSelectedRoom && !_room.IsOverseeReadOnly;

    /// <summary>True when sending an omnichannel internal note.</summary>
    public bool IsInternalNoteMode => _room.IsOmnichannelRoom && this.ActiveComposerMode == ComposerMode.InternalNote;

    /// <summary>True when an inline quote-reply target is attached to the composer.</summary>
    public bool HasActiveQuoteReply => this.ActiveQuoteReply is not null;

    /// <summary>Author name of the active quote-reply target.</summary>
    public string QuoteReplyAuthor => this.ActiveQuoteReply?.AuthorName ?? string.Empty;

    /// <summary>Snippet text of the active quote-reply target.</summary>
    public string QuoteReplySnippet => this.ActiveQuoteReply?.Snippet ?? string.Empty;

    /// <summary>True when a public reply cannot be sent; internal notes stay possible.</summary>
    public bool IsSendBlocked => this.IsChannelSendRefused || this.IsReplyWindowBlocked;

    /// <summary>
    /// True when the composer text input accepts typing. A closed reply window leaves it enabled: the draft stays editable and
    /// a composition in progress is not cut off.
    /// </summary>
    public bool IsComposerInputEnabled => !this.IsChannelSendRefused;

    /// <summary>
    /// One line shown above the composer while sending is blocked. It names the reason only for a closed reply window, which
    /// the agent can act on; anything else about the channel account stays neutral.
    /// </summary>
    public string SendUnavailableText
        => _loc.Get(!this.IsChannelSendRefused && this.IsReplyWindowBlocked ? "OmnichannelReplyWindowClosedText" : "OmnichannelSendUnavailableText");

    private bool IsChannelSendRefused
        => (_room.IsOmnichannelRoom && _room.IsExternalSendUnavailable && !this.IsInternalNoteMode) || _room.ActiveRoomRefusesSend;

    private bool IsReplyWindowBlocked => _room.IsOmnichannelRoom && !this.IsInternalNoteMode && _room.ReplyWindow.IsClosed;

    /// <summary>True when the Send button can submit a message.</summary>
    public bool CanSendMessage => this.CanSend(this.ComposerText);

    /// <summary>True when Send can submit what the composer will hold once the IME composition is committed.</summary>
    public bool CanSubmitComposer => this.CanSend(this.ComposerTextWithPreedit);

    /// <summary>True when the composer holds text, an active composition or a queued attachment.</summary>
    public bool HasComposerContent
        => !string.IsNullOrWhiteSpace(this.ComposerText) || !string.IsNullOrWhiteSpace(this.ComposerPreeditText) || this.Attachments.HasPendingAttachment;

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

    /// <summary>Localized composer placeholder text.</summary>
    public string ComposerWatermark
        => this.IsInternalNoteMode
            ? _loc.Get("ComposerNotePlaceholder")
            : (this.Formatting.IsFormattingToolbarOpen
                ? _loc.ComposerFormatWatermark
                : (_room.IsOmnichannelRoom
                    ? _loc.Get("ComposerOmnichannelReplyPlaceholder")
                    : _loc.Format("ComposerPublicPlaceholder", _room.ActiveRoomTitle).Trim()));

    /// <summary>Localized send button label.</summary>
    public string SendButtonLabel
        => this.IsInternalNoteMode
            ? _loc.Get("SaveNoteActionLabel")
            : _loc.Get("SendActionLabel");

    /// <summary>Stops the typing indicator and keeps the draft of the room that is about to be left.</summary>
    internal void LeaveActiveRoom()
    {
        this.QuickBoardModal.Notice.Clear();
        this.Typing.Stop();
        this.SaveActiveDraft();
    }

    /// <summary>
    /// Drops everything kept for a room the member left or deleted. A room that is only missing from a reloaded
    /// list may come back, so that alone never calls this.
    /// </summary>
    internal void ForgetRoom(Guid roomId)
    {
        _draftStore.Forget(roomId);
        _ = _session.SaveDraftAsync(roomId, null, CancellationToken.None);
        if (this.Attachments.IsShowingRoom(roomId))
        {
            this.ComposerText = string.Empty;
            this.ActiveQuoteReply = null;
            this.ActiveComposerMode = ComposerMode.PublicReply;
            this.Attachments.ForgetShownRoom();
        }
    }

    /// <summary>Applies changed preferences; <paramref name="previous"/> is what was in force before.</summary>
    internal void ApplyPreferences(WorkspacePreferences previous, bool sendOnEnter)
    {
        bool suggestLinksEnabledNow = !previous.SuggestClipboardLinks && _preferences.Current.SuggestClipboardLinks;
        this.SendOnEnter = sendOnEnter;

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
            this.ClipboardLink.SuggestedClipboardLink = string.Empty;
        }
        else if (suggestLinksEnabledNow)
        {
            _ = this.ClipboardLink.RefreshClipboardSuggestionAsync();
        }

        this.UpdateTypingState();
        this.Autocomplete.Update(this.ComposerText);
    }

    /// <summary>Shows the organization's quick replies in the library.</summary>
    internal void ShowQuickReplies(IReadOnlyList<QuickReplyTemplate> replies) => this.QuickReplyLibrary.Rebuild(replies);

    /// <summary>Re-reads the member's rights in the quick-reply library.</summary>
    internal void NotifyPermissionsChanged()
    {
        this.QuickReplyLibrary.NotifyPermissionsChanged();
        this.QuickReplyLibrary.Rebuild(_cache.QuickReplies);
    }

    /// <summary>Re-reads the localized texts.</summary>
    internal void NotifyLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.ComposerWatermark));
        this.OnPropertyChanged(nameof(this.SendButtonLabel));
        this.OnPropertyChanged(nameof(this.SendUnavailableText));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _draftStore.ClearAll();
        this.Attachments.Close();
        this.Autocomplete.Dispose();
    }

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ActiveRoomViewModel.IsOmnichannelRoom):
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
                this.NotifySendBlockedChanged();
                this.OnPropertyChanged(nameof(this.IsComposerInputEnabled));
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

    private void OnReplyWindowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReplyWindowViewModel.IsClosed))
        {
            this.NotifySendBlockedChanged();
        }
    }

    private void NotifySendBlockedChanged()
    {
        this.OnPropertyChanged(nameof(this.IsSendBlocked));
        this.OnPropertyChanged(nameof(this.SendUnavailableText));
        this.OnPropertyChanged(nameof(this.CanSendMessage));
        this.OnPropertyChanged(nameof(this.CanSubmitComposer));
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceNavigationViewModel.IsCompactLayout):
                this.Panels.NotifyLayoutChanged();
                break;
            default:
                break;
        }
    }

    private void OnAttachmentsChanged()
    {
        this.OnPropertyChanged(nameof(this.CanSendMessage));
        this.OnPropertyChanged(nameof(this.CanSubmitComposer));
        this.OnPropertyChanged(nameof(this.HasComposerContent));
        this.CloseToolPanelWhenComposing();
    }

    private void OnFormattingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComposerFormattingViewModel.IsFormattingToolbarOpen))
        {
            this.OnPropertyChanged(nameof(this.ComposerWatermark));
        }
    }

    /// <summary>Sends the current composer text (or internal note) and clears the draft.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendMessageAsync(CancellationToken ct)
    {
        if (!this.CanSendMessage || !ComposerLimits.BodyFits(this.ComposerText, _room.IsOmnichannelRoom, this.IsInternalNoteMode))
        {
            return;
        }

        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly)
        {
            return;
        }

        List<PendingAttachmentItemViewModel> queued = [.. this.Attachments.PendingAttachments];
        string typed = this.ComposerText;
        string normalizedBody = VietnameseTextFolder.NormalizeForSend(this.ComposerText);
        if (string.IsNullOrEmpty(normalizedBody) && queued.Count == 0)
        {
            return;
        }

        if (_preferences.Current.EnableEmojiShortcuts)
        {
            normalizedBody = ComposerLimits.PreferIfFits(EmojiShortcutExpander.Expand(normalizedBody), normalizedBody, _room.IsOmnichannelRoom, this.IsInternalNoteMode);
        }

        Guid clientMsgId = Guid.CreateVersion7();
        QuoteReplyPreview? quote = this.ActiveQuoteReply;
        bool isNote = this.IsInternalNoteMode;
        ComposerMentionTracker.MentionResolution mentions = this.Autocomplete.ResolveMentions(normalizedBody);
        IReadOnlyList<ChannelMentionWire> channelMentions = this.IsChannelMentionComposerState ? this.Autocomplete.ResolveChannelMentions(normalizedBody) : [];

        this.ComposerText = string.Empty;
        this.Attachments.ClearPendingAttachment();
        this.ActiveQuoteReply = null;
        this.Panels.CloseAll();
        this.Autocomplete.Clear();
        _draftStore.Remove(room.RoomId);
        _ = _session.SaveDraftAsync(room.RoomId, null, CancellationToken.None);

        int forgetCount = _draftStore.ForgetCount(room.RoomId);
        if (queued.Count == 0)
        {
            OutgoingMessage message = new(room.RoomId, clientMsgId, normalizedBody)
            {
                Quote = quote,
                IsInternalNote = isNote,
                MentionIds = mentions.MemberIds,
                MentionAll = mentions.MentionAll,
                ChannelMentions = channelMentions,
            };
            ChatMessageItem sent = await message.SendAsync(_session, _time, ct).ConfigureAwait(true);
            if (!isNote && this.TryRestoreLateReply(room.RoomId, sent, typed, quote, []))
            {
                return;
            }

            if (sent.DeliveryState == MessageDeliveryState.Failed && !sent.IsRefusalTransient && room.IsStranger)
            {
                _room.MarkStrangerMessageBlocked();
            }
            else
            {
                _ = this.Show(message, sent, forgetCount);
            }
        }
        else
        {
            // Once one is held on this device, the following ones are held unsent too, so that they stay in order.
            bool held = false;
            for (int i = 0; i < queued.Count; i++)
            {
                PendingAttachmentItemViewModel item = queued[i];
                Guid itemClientId = i == 0 ? clientMsgId : Guid.CreateVersion7();
                string itemBody = i == 0 ? normalizedBody : string.Empty;
                OutgoingMessage message = new(room.RoomId, itemClientId, item.File is null && itemBody.Length == 0 ? item.FileName : itemBody)
                {
                    Quote = i == 0 ? quote : null,
                    IsInternalNote = isNote,
                    MentionIds = i == 0 ? mentions.MemberIds : [],
                    MentionAll = i == 0 && mentions.MentionAll,
                    File = item.File,
                    Preview = item.Preview,
                };

                ChatMessageItem sent = held
                    ? message.Unsent(_session, _time, MessageDeliveryState.Failed) with { IsRefusalTransient = true }
                    : await message.SendAsync(_session, _time, ct).ConfigureAwait(true);

                if (!held && !isNote && this.TryRestoreLateReply(room.RoomId, sent, i == 0 ? typed : string.Empty, message.Quote, queued.GetRange(i, queued.Count - i)))
                {
                    return;
                }

                held = this.Show(message, sent, forgetCount) || held;
            }
        }

        this.SendCompleted?.Invoke();
    }

    // Puts the result of a send into its room's timeline. True when the message is now held on this device.
    private bool Show(OutgoingMessage message, ChatMessageItem result, int forgetCount)
    {
        // A room the member left or deleted meanwhile keeps nothing.
        if (_draftStore.ForgetCount(message.RoomId) != forgetCount)
        {
            return false;
        }

        ChatMessageItem? row = _cache.Settle(message, result);
        if (row is null)
        {
            return false;
        }

        this.MessageSent?.Invoke(message.RoomId, row);
        return row.IsKept;
    }

    // A reply refused as too late was never stored, so what the agent wrote goes back into the composer instead of the
    // timeline. When the agent already started something else there, the failed message stays in the timeline instead.
    private bool TryRestoreLateReply(Guid roomId, ChatMessageItem sent, string text, QuoteReplyPreview? quote, IReadOnlyList<PendingAttachmentItemViewModel> unsent)
    {
        // The send result says it: the room's own update reaches the cache later, through the dispatcher.
        if (!sent.IsRefusedAsLate)
        {
            return false;
        }

        if (roomId != _room.ActiveRoomId)
        {
            // Without draft restore the room would not show a draft on return, so the failed message stays in its timeline.
            if (!_preferences.Current.AutoRestoreDrafts || unsent.Count > 0 || _draftStore.TryGet(roomId, out _))
            {
                return false;
            }

            _draftStore.Save(roomId, text, quote, ComposerMode.PublicReply);
            if (_draftStore.TryGet(roomId, out RoomDraftState? draft))
            {
                _ = _session.SaveDraftAsync(roomId, draft, CancellationToken.None);
            }

            this.ListInvalidated?.Invoke();
            return true;
        }

        if (this.HasComposerContent)
        {
            return false;
        }

        this.ComposerText = text;
        this.ActiveQuoteReply = quote;
        this.Attachments.Restore(unsent);
        return true;
    }

    /// <summary>Sets omnichannel composer mode to Public Customer Reply.</summary>
    [RelayCommand]
    private void SetPublicReplyMode() => this.ActiveComposerMode = ComposerMode.PublicReply;

    /// <summary>Sets omnichannel composer mode to Internal Agent Note.</summary>
    [RelayCommand]
    private void SetInternalNoteMode() => this.ActiveComposerMode = ComposerMode.InternalNote;

    /// <summary>Toggles between Public Customer Reply and Internal Agent Note in mobile omnichannel view.</summary>
    [RelayCommand]
    private void ToggleOmnichannelComposerMode()
        => this.ActiveComposerMode = this.ActiveComposerMode == ComposerMode.PublicReply
            ? ComposerMode.InternalNote
            : ComposerMode.PublicReply;

    /// <summary>Cancels the active inline quote-reply target.</summary>
    [RelayCommand]
    private void CancelQuoteReply() => this.ActiveQuoteReply = null;

    [RelayCommand]
    private void OpenCreatePoll()
    {
        if (this.IsComposerVisible)
        {
            this.Panels.IsMobileToolsOpen = false;
            this.PollModal.Open();
        }
    }

    private async Task SendPlainMessageDirectAsync(string body)
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly || this.IsSendBlocked || string.IsNullOrWhiteSpace(body))
        {
            return;
        }

        OutgoingMessage message = new(room.RoomId, Guid.CreateVersion7(), body.Trim()) { IsInternalNote = this.IsInternalNoteMode };
        int forgetCount = _draftStore.ForgetCount(room.RoomId);
        ChatMessageItem sent = await message.SendAsync(_session, _time).ConfigureAwait(true);
        _ = this.Show(message, sent, forgetCount);
        this.SendCompleted?.Invoke();
    }

    private void InsertEmojiIntoComposer(string emoji)
    {
        this.ComposerText = (this.ComposerText ?? string.Empty) + emoji;
        this.FocusComposerRequested?.Invoke();
    }

    /// <summary>Inserts a quick-reply template from the omnichannel drawer into the composer for review.</summary>
    private void InsertQuickReply(QuickReplyTemplate? template)
    {
        if (template is null || !this.IsComposerVisible)
        {
            return;
        }

        this.ComposerText = template.Content;
        this.Panels.IsMobileQuickRepliesOpen = false;
    }

    partial void OnComposerPreeditTextChanged(string value)
    {
        _ = value;
        this.CloseToolPanelWhenComposing();
    }

    // The compact row drops the "more" button once there is content, so its panel closes with it. The sticker
    // drawer stays: picking an emoji is what adds the content.
    private void CloseToolPanelWhenComposing()
    {
        if (this.HasComposerContent)
        {
            this.Panels.IsMobileToolsOpen = false;
        }
    }

    partial void OnComposerTextChanged(string value)
    {
        this.CloseToolPanelWhenComposing();
        this.Autocomplete.OnTextChanged(value, this.ComposerCaretIndex);
        this.UpdateTypingState();
        this.ClipboardLink.OnTextChanged(value);
    }

    /// <summary>Called by the view after the composer caret moved; re-evaluates the mention trigger for the current text.</summary>
    public void NotifyComposerCaretMoved(int caretIndex)
    {
        this.ComposerCaretIndex = caretIndex;
        this.Autocomplete.OnCaretMoved(caretIndex);
    }

    private void ApplyChannelMention(string text, int caret)
    {
        this.ComposerCaretIndex = caret;
        this.ComposerText = text;
        this.FocusComposerRequested?.Invoke();
    }

    /// <summary>The sender of the quoted row got a name: the quote above the composer follows.</summary>
    internal void RefreshQuoteAuthor()
    {
        if (this.ActiveQuoteReply is { } quote
            && _cache.TryGetRoomMessages(_room.ActiveRoomId, out List<ChatMessageItem>? rows)
            && rows?.Find(m => m.MessageId == quote.TargetMessageId) is { } target
            && target.SenderName != quote.AuthorName)
        {
            this.ActiveQuoteReply = quote with { AuthorName = target.SenderName };
        }
    }

    internal void StartQuoteReply(Guid messageId, Guid senderId, string authorName, string body)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        string snippet = body.Length > 80 ? body[..80] + "…" : body;
        this.ActiveQuoteReply = new QuoteReplyPreview(messageId, authorName, snippet);

        if (_room.IsGroupOrChannel
            && !_room.IsOmnichannelRoom
            && senderId != Guid.Empty
            && senderId != _session.Account.MemberId
            && !string.IsNullOrWhiteSpace(authorName))
        {
            string mentionToken = "@" + authorName.Trim();
            if (!this.ComposerText.Contains(mentionToken, StringComparison.OrdinalIgnoreCase))
            {
                this.ComposerText = string.IsNullOrWhiteSpace(this.ComposerText)
                    ? mentionToken + " "
                    : mentionToken + " " + this.ComposerText;
            }

            this.Autocomplete.Pick(senderId, mentionToken);
        }

        this.FocusComposerRequested?.Invoke();
    }

    private void UpdateTypingState()
        => this.Typing.Update(
            _room.ActiveRoomId,
            _preferences.Current.SendTypingIndicator
                && _room.ActiveRoomId != Guid.Empty
                && this.IsComposerVisible
                && !string.IsNullOrWhiteSpace(this.ComposerText));

    internal void SaveActiveDraft()
    {
        if (_room.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        if (!_preferences.Current.AutoRestoreDrafts)
        {
            _draftStore.Remove(_room.ActiveRoomId);
            return;
        }

        _draftStore.Save(_room.ActiveRoomId, this.ComposerText, this.ActiveQuoteReply, this.ActiveComposerMode);
        RoomDraftState? persisted = _draftStore.TryGet(_room.ActiveRoomId, out RoomDraftState? current) ? current : null;
        _ = _session.SaveDraftAsync(_room.ActiveRoomId, persisted, CancellationToken.None);
        this.ListInvalidated?.Invoke();
    }

    internal void RestoreDraftForRoom(Guid roomId)
    {
        this.Attachments.ShowRoom(roomId);
        this.Autocomplete.ChannelMentionPicker.SetConversation(roomId);
        if (_preferences.Current.AutoRestoreDrafts && _draftStore.TryGet(roomId, out RoomDraftState? draft) && draft is not null)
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

        this.RefreshQuoteAuthor();
        this.ComposerPreeditText = string.Empty;
        this.ComposerSelection = null;
        this.Autocomplete.Reset(this.ComposerText);
    }

    internal void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.ShowQuickReplies(updated);
        this.Autocomplete.Update(this.ComposerText);
    }

    private bool CanSend(string text)
        => this.IsComposerVisible
            && !this.IsSendBlocked
            && !(this.IsInternalNoteMode && this.Attachments.HasPendingAttachment)
            && ComposerLimits.BodyFits(text, _room.IsOmnichannelRoom, this.IsInternalNoteMode)
            && (!string.IsNullOrWhiteSpace(text) || this.Attachments.HasPendingAttachment)
            && string.IsNullOrEmpty(this.Autocomplete.LimitTextFor(text));
}

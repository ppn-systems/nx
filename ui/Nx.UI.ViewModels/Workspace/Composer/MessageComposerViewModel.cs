// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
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
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The composer of the open room: text and IME preedit, mode, quote reply, attachments, pickers, suggestions,
/// mentions, formatting, clipboard, drafts, typing, the mobile tool panels and send.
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
    private readonly IFilePickerService _filePickerService;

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
        _filePickerService = filePickerService;
        _clipboardTextProvider = clipboardTextProvider;
        _clipboardMediaProvider = clipboardMediaProvider;
        _captureScreenRequested = captureScreenRequested;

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
        this.ChannelMentionPicker = new ChannelMentionPickerViewModel(_session.GroupParticipantClient, _loc, () => _cache.FindRoom(_room.ActiveRoomId), () => this.IsChannelMentionComposerState);
        this.QuickBoardModal = new QuickBoardModalViewModel(
            _session,
            _loc,
            _time,
            _room,
            () => this.IsComposerVisible,
            () => this.IsMobileToolsOpen = false,
            roomId => _room.Board.ReloadAsync(roomId),
            this.SendPlainMessageDirectAsync);
        this.SendContactModal = new SendContactModalViewModel(
            _session,
            _loc,
            () => this.IsComposerVisible,
            () => this.IsMobileToolsOpen = false,
            this.SendPlainMessageDirectAsync);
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

    /// <summary>Stops the typing indicator and keeps the draft of the room that is about to be left.</summary>
    internal void LeaveActiveRoom()
    {
        this.QuickBoardModal.Notice.Clear();
        if (_lastSentTypingState)
        {
            _lastSentTypingState = false;
            this.IsShowingTypingIndicator = false;
            _room.Presence.SendTyping(_lastTypingRoomId, false);
        }

        this.SaveActiveDraft();
    }

    /// <summary>
    /// Drops everything kept for a room the member left or deleted. A room that is only missing from a reloaded
    /// list may come back, so that alone never calls this.
    /// </summary>
    internal void ForgetRoom(Guid roomId)
    {
        _forgetCounts[roomId] = _forgetCounts.GetValueOrDefault(roomId) + 1;
        _draftStore.Forget(roomId);
        _ = _session.SaveDraftAsync(roomId, null, CancellationToken.None);
        if (roomId == _trayRoomId)
        {
            // The room may still be on screen, so the tray keeps pointing at it.
            _trayRoom = null;
            this.ComposerText = string.Empty;
            this.ActiveQuoteReply = null;
            this.ActiveComposerMode = ComposerMode.PublicReply;
            this.PendingAttachments.Clear();
            this.NotifyPendingAttachmentsChanged();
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
            this.SuggestedClipboardLink = string.Empty;
        }
        else if (suggestLinksEnabledNow)
        {
            _ = this.RefreshClipboardSuggestionAsync();
        }

        this.UpdateTypingState();
        this.UpdateSuggestions(this.ComposerText);
    }

    /// <summary>Closes the mobile tool grid, quick-reply drawer and sticker drawer.</summary>
    internal void CloseToolPanels()
    {
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
    }

    /// <summary>Shows the organization's quick replies in the drawer and the library.</summary>
    internal void ShowQuickReplies(IReadOnlyList<QuickReplyTemplate> replies)
    {
        this.DrawerQuickReplies.ReplaceAll(replies);
        this.QuickReplyLibrary.Rebuild(replies);
    }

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
        _disposed = true;
        _draftStore.ClearAll();
        this.PendingAttachments.Clear();
        this.ChannelMentionPicker.Dispose();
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
                this.OnPropertyChanged(nameof(this.IsMobileToolsPanelVisible));
                this.OnPropertyChanged(nameof(this.IsMobileQuickRepliesPanelVisible));
                this.OnPropertyChanged(nameof(this.IsMobileStickerPanelVisible));
                break;
            default:
                break;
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

        List<PendingAttachmentItemViewModel> queued = [.. this.PendingAttachments];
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
        ComposerMentionTracker.MentionResolution mentions = _mentions.Resolve(normalizedBody, _cache.ActiveMembers, _session.Account.MemberId, allowAll: _room.IsGroupOrChannel && !_room.IsOmnichannelRoom);
        IReadOnlyList<ChannelMentionWire> channelMentions = this.IsChannelMentionComposerState ? _channelMentions.Resolve(normalizedBody) : [];

        this.ComposerText = string.Empty;
        this.PendingAttachments.Clear();
        this.NotifyPendingAttachmentsChanged();
        this.ActiveQuoteReply = null;
        this.HasSuggestions = false;
        this.Suggestions.Clear();
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
        _mentions.Clear();
        _channelMentions.Clear();
        this.ChannelMentionPicker.Close();
        _draftStore.Remove(room.RoomId);
        _ = _session.SaveDraftAsync(room.RoomId, null, CancellationToken.None);

        int forgetCount = _forgetCounts.GetValueOrDefault(room.RoomId);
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
        if (_forgetCounts.GetValueOrDefault(message.RoomId) != forgetCount)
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
        for (int i = 0; i < unsent.Count; i++)
        {
            this.PendingAttachments.Add(unsent[i]);
        }

        this.NotifyPendingAttachmentsChanged();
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

    /// <summary>Toggles the expandable 4x2 mobile composer tool grid.</summary>
    [RelayCommand]
    private void ToggleMobileTools()
    {
        bool next = !this.IsMobileToolsOpen;
        this.IsMobileToolsOpen = next;
        if (next)
        {
            this.IsMobileQuickRepliesOpen = false;
            this.IsMobileStickerOpen = false;
        }
    }

    /// <summary>Toggles the inline mobile sticker/emoji drawer below the composer.</summary>
    [RelayCommand]
    private void ToggleMobileSticker()
    {
        bool next = !this.IsMobileStickerOpen;
        this.IsMobileStickerOpen = next;
        if (next)
        {
            this.IsMobileToolsOpen = false;
            this.IsMobileQuickRepliesOpen = false;
        }
    }

    /// <summary>Toggles the inline mobile quick-replies drawer below the composer.</summary>
    [RelayCommand]
    private void ToggleMobileQuickReplies()
    {
        bool next = !this.IsMobileQuickRepliesOpen;
        this.IsMobileQuickRepliesOpen = next;
        if (next)
        {
            this.IsMobileToolsOpen = false;
            this.IsMobileStickerOpen = false;
        }
    }

    /// <summary>Cancels the active inline quote-reply target.</summary>
    [RelayCommand]
    private void CancelQuoteReply() => this.ActiveQuoteReply = null;

    /// <summary>Raised when a formatting button requests wrapping or prefixing the current selection.</summary>
    public event Action<string, string, bool>? ApplyTextFormatRequested;

    /// <summary>
    /// Call before a screen capture starts. The returned action attaches the capture to the room that is open now,
    /// whatever is open when it ends, and returns <see langword="false"/> when nothing was attached.
    /// </summary>
    public Func<ChatAttachmentPreview, PickedMediaFile?, bool> PrepareScreenshotAttachment()
    {
        AttachmentOrigin origin = this.IsComposerVisible ? this.OpenRoomOrigin() : default;
        return (preview, file) => this.AttachScreenshot(origin, preview, file);
    }

    private bool AttachScreenshot(AttachmentOrigin origin, ChatAttachmentPreview preview, PickedMediaFile? file)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if ((origin.RoomId == _trayRoomId && !this.IsComposerVisible)
            || this.FindAttachmentRoom(origin) is not { } room)
        {
            return false;
        }

        this.StartAdding(origin);
        if (file is not null && this.RefuseAttachment(room, file))
        {
            return false;
        }

        this.AddPendingAttachment(origin.RoomId, new PendingAttachmentItemViewModel(preview, file, this.RemovePendingAttachment));
        return true;
    }

    /// <summary>Attempts to paste clipboard images or files into the pending attachments tray.</summary>
    public async Task<bool> TryPasteMediaFromClipboardAsync()
    {
        if (!this.IsComposerVisible || _clipboardMediaProvider is null)
        {
            return false;
        }

        AttachmentOrigin origin = this.OpenRoomOrigin();
        IReadOnlyList<PickedMediaFile> media = await _clipboardMediaProvider().ConfigureAwait(true);
        if (media.Count == 0)
        {
            return false;
        }

        this.StartAdding(origin);

        for (int i = 0; i < media.Count; i++)
        {
            PickedMediaFile file = media[i];
            bool isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            this.StagePickedFile(origin, file, isImage);
        }

        return true;
    }

    /// <summary>Inspects the clipboard for an HTTP/HTTPS URL when <see cref="UserPreferences.SuggestClipboardLinks"/> is enabled.</summary>
    public async Task RefreshClipboardSuggestionAsync()
    {
        if (!_preferences.Current.SuggestClipboardLinks || !this.IsComposerVisible || _clipboardTextProvider is null)
        {
            this.SuggestedClipboardLink = string.Empty;
            return;
        }

        string? clipboardText = await _clipboardTextProvider().ConfigureAwait(true);
        string url = ClipboardUrlExtractor.ExtractFirstHttpUrl(clipboardText);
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

    /// <summary>Removes all queued attachments from the composer.</summary>
    [RelayCommand]
    private void ClearPendingAttachment()
    {
        this.PendingAttachments.Clear();
        this.NotifyPendingAttachmentsChanged();
    }

    [RelayCommand]
    private void ToggleFormattingToolbar()
    {
        this.IsMobileToolsOpen = false;
        this.IsFormattingToolbarOpen = !this.IsFormattingToolbarOpen;
    }

    [RelayCommand]
    private void FormatBold() => this.ApplyFormatOrFallback("**", "**", isLinePrefix: false);

    [RelayCommand]
    private void FormatItalic() => this.ApplyFormatOrFallback("*", "*", isLinePrefix: false);

    [RelayCommand]
    private void FormatUnderline() => this.ApplyFormatOrFallback("__", "__", isLinePrefix: false);

    [RelayCommand]
    private void FormatStrikethrough() => this.ApplyFormatOrFallback("~~", "~~", isLinePrefix: false);

    [RelayCommand]
    private void FormatCode() => this.ApplyFormatOrFallback("`", "`", isLinePrefix: false);

    [RelayCommand]
    private void FormatHeading() => this.ApplyFormatOrFallback("# ", string.Empty, isLinePrefix: true);

    [RelayCommand]
    private void FormatBulletList() => this.ApplyFormatOrFallback("- ", string.Empty, isLinePrefix: true);

    [RelayCommand]
    private void FormatNumberedList() => this.ApplyFormatOrFallback("1. ", string.Empty, isLinePrefix: true);

    [RelayCommand]
    private void ClearFormatting()
    {
        if (string.IsNullOrEmpty(this.ComposerText))
        {
            return;
        }

        this.ComposerText = this.ComposerText
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("~~", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task CapturePreferredScreenAsync()
        => _captureScreenRequested is null ? Task.CompletedTask : _captureScreenRequested(this.PreferScreenshotWithWindow);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task SelectAndCaptureScreenAsync(bool includeWindow)
    {
        this.PreferScreenshotWithWindow = includeWindow;
        return _captureScreenRequested is null ? Task.CompletedTask : _captureScreenRequested(includeWindow);
    }

    [RelayCommand]
    private void OpenCreatePoll()
    {
        if (this.IsComposerVisible)
        {
            this.IsMobileToolsOpen = false;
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
        int forgetCount = _forgetCounts.GetValueOrDefault(room.RoomId);
        ChatMessageItem sent = await message.SendAsync(_session, _time).ConfigureAwait(true);
        _ = this.Show(message, sent, forgetCount);
        this.SendCompleted?.Invoke();
    }

    private void InsertEmojiIntoComposer(string emoji)
    {
        this.ComposerText = (this.ComposerText ?? string.Empty) + emoji;
        this.FocusComposerRequested?.Invoke();
    }

    private void ApplyFormatOrFallback(string prefix, string suffix, bool isLinePrefix)
    {
        if (this.ApplyTextFormatRequested is not null)
        {
            this.ApplyTextFormatRequested.Invoke(prefix, suffix, isLinePrefix);
            return;
        }

        string current = this.ComposerText ?? string.Empty;
        this.ComposerText = isLinePrefix ? prefix + current : prefix + current + suffix;
    }

    private void RemovePendingAttachment(Guid itemId)
    {
        for (int i = 0; i < this.PendingAttachments.Count; i++)
        {
            if (this.PendingAttachments[i].ItemId == itemId)
            {
                this.PendingAttachments.RemoveAt(i);
                this.NotifyPendingAttachmentsChanged();
                break;
            }
        }
    }

    private void NotifyPendingAttachmentsChanged()
    {
        this.OnPropertyChanged(nameof(this.HasPendingAttachment));
        this.OnPropertyChanged(nameof(this.PendingAttachmentsHeaderText));
        this.OnPropertyChanged(nameof(this.PendingAttachmentLabel));
        this.OnPropertyChanged(nameof(this.CanSendMessage));
        this.OnPropertyChanged(nameof(this.CanSubmitComposer));
        this.OnPropertyChanged(nameof(this.HasComposerContent));
        this.CloseToolPanelWhenComposing();
    }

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
            if (suggestion.TargetMemberId is { } memberId)
            {
                _mentions.Pick(memberId, suggestion.ReplacementText);
            }
        }

        this.HasSuggestions = false;
        this.Suggestions.Clear();
    }

    /// <summary>Inserts a quick-reply template from the omnichannel drawer into the composer for review.</summary>
    private void InsertQuickReply(QuickReplyTemplate? template)
    {
        if (template is null || !this.IsComposerVisible)
        {
            return;
        }

        this.ComposerText = template.Content;
        this.IsMobileQuickRepliesOpen = false;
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
            this.IsMobileToolsOpen = false;
        }
    }

    partial void OnComposerTextChanged(string value)
    {
        this.CloseToolPanelWhenComposing();
        _channelMentions.OnTextChanged(value);
        this.ChannelMentionPicker.Update(value, this.ComposerCaretIndex, _channelMentions);
        this.UpdateSuggestions(value);
        this.UpdateTypingState();
        if (!string.IsNullOrEmpty(this.SuggestedClipboardLink)
            && !string.IsNullOrEmpty(value)
            && value.Contains(this.SuggestedClipboardLink, StringComparison.Ordinal))
        {
            this.SuggestedClipboardLink = string.Empty;
        }
    }

    /// <summary>Called by the view after the composer caret moved; re-evaluates the mention trigger for the current text.</summary>
    public void NotifyComposerCaretMoved(int caretIndex)
    {
        this.ComposerCaretIndex = caretIndex;
        this.ChannelMentionPicker.Update(this.ComposerText, caretIndex, _channelMentions);
    }

    /// <summary>Accepts the highlighted mention candidate into the composer. Returns <see langword="false"/> when nothing was accepted.</summary>
    public bool TryAcceptChannelMention()
        => this.TryAcceptChannelMentionAt(this.ChannelMentionPicker.SelectedIndex);

    /// <summary>Accepts the mention candidate at <paramref name="index"/> into the composer (a click).</summary>
    public bool TryAcceptChannelMentionAt(int index)
        => this.ApplyChannelMention(this.ChannelMentionPicker.TryAcceptAt(index, this.ComposerText, _channelMentions, out string newText, out int newCaret), newText, newCaret);

    private bool ApplyChannelMention(bool accepted, string newText, int newCaret)
    {
        if (!accepted)
        {
            return false;
        }

        this.ComposerCaretIndex = newCaret;
        this.ComposerText = newText;
        this.FocusComposerRequested?.Invoke();
        return true;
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

            _mentions.Pick(senderId, mentionToken);
        }

        this.FocusComposerRequested?.Invoke();
    }

    private void UpdateTypingState()
    {
        bool shouldBeTyping = _preferences.Current.SendTypingIndicator
            && _room.ActiveRoomId != Guid.Empty
            && this.IsComposerVisible
            && !string.IsNullOrWhiteSpace(this.ComposerText);

        this.IsShowingTypingIndicator = shouldBeTyping;
        if (!shouldBeTyping && _lastSentTypingState == shouldBeTyping && _lastTypingRoomId == _room.ActiveRoomId)
        {
            return;
        }

        if (_lastSentTypingState && _lastTypingRoomId != Guid.Empty && _lastTypingRoomId != _room.ActiveRoomId)
        {
            _room.Presence.SendTyping(_lastTypingRoomId, false);
        }

        if (_room.ActiveRoomId != Guid.Empty && (shouldBeTyping || _lastSentTypingState))
        {
            _lastSentTypingState = shouldBeTyping;
            _lastTypingRoomId = _room.ActiveRoomId;
            _room.Presence.SendTyping(_room.ActiveRoomId, shouldBeTyping);
        }
        else
        {
            _lastSentTypingState = false;
            _lastTypingRoomId = _room.ActiveRoomId;
        }
    }

    private void UpdateSuggestions(string? text)
    {
        List<ComposerSuggestionItemViewModel> matches = ComposerAutocompleteEngine.BuildSuggestions(
            text,
            _room.IsOmnichannelRoom,
            _preferences.Current.EnableQuickReplySuggestions,
            _preferences.Current.EnableMentionSuggestions && !_room.IsOmnichannelRoom,
            _cache.QuickReplies,
            _cache.ActiveMembers,
            _session.Account.MemberId,
            _room.IsGroupOrChannel && !_room.IsOmnichannelRoom,
            _loc.Get("ComposerMentionAllHint"));

        if (matches.Count == 0)
        {
            this.HasSuggestions = false;
            this.Suggestions.Clear();
            return;
        }

        this.Suggestions.ReplaceAll(matches);
        this.HasSuggestions = true;
    }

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
        this.ShowAttachmentsOfRoom(roomId);
        this.ChannelMentionPicker.SetConversation(roomId);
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

        this.ComposerPreeditText = string.Empty;
        this.ComposerSelection = null;
        this.HasSuggestions = false;
        this.Suggestions.Clear();
        _mentions.Clear();
        _channelMentions.Reset(this.ComposerText);
        this.ChannelMentionPicker.Close();
    }

    internal void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.ShowQuickReplies(updated);
        this.UpdateSuggestions(this.ComposerText);
    }

    private int _pickerOpen;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendImageAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        await this.PickAndStageAsync(_filePickerService.PickImagesAsync, isImage: true, ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFileAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        await this.PickAndStageAsync(_filePickerService.PickAttachmentFilesAsync, isImage: false, ct).ConfigureAwait(true);
    }

    private async Task PickAndStageAsync(
        Func<CancellationToken, Task<IReadOnlyList<PickedMediaFile>>> pick,
        bool isImage,
        CancellationToken ct)
    {
        // AsyncRelayCommand only guards Execute/CanExecute, not a direct ExecuteAsync: allow one OS picker at a time.
        if (Interlocked.Exchange(ref _pickerOpen, 1) != 0)
        {
            return;
        }

        try
        {
            AttachmentOrigin origin = this.OpenRoomOrigin();
            IReadOnlyList<PickedMediaFile> files = await pick(ct).ConfigureAwait(true);
            if (files.Count > 0)
            {
                this.StartAdding(origin);
            }

            for (int i = 0; i < files.Count; i++)
            {
                this.StagePickedFile(origin, files[i], isImage);
            }
        }
        finally
        {
            Volatile.Write(ref _pickerOpen, 0);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFolderAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        AttachmentOrigin origin = this.OpenRoomOrigin();
        PickedMediaFile? zip = await _filePickerService.PickFolderAsZipAsync(ct).ConfigureAwait(true);
        if (zip is not null)
        {
            this.StartAdding(origin);
            this.StagePickedFile(origin, zip, isImage: false);
        }
    }

    // Once per add action, before its first file: a refusal within the action then stays, whatever the order.
    private void StartAdding(AttachmentOrigin origin)
        => _omnichannel.ClearError(OmnichannelAction.Attachment, origin.RoomId);

    private void StagePickedFile(AttachmentOrigin origin, PickedMediaFile file, bool isImage)
    {
        if (this.FindAttachmentRoom(origin) is not { } room || this.RefuseAttachment(room, file))
        {
            return;
        }

        this.AddPendingAttachment(origin.RoomId, new PendingAttachmentItemViewModel(ComposerAttachmentPolicy.CreatePreview(file, isImage), file, this.RemovePendingAttachment));
    }

    // Taken when the member starts to add a file: the room, and how to tell later that it was left meanwhile.
    private AttachmentOrigin OpenRoomOrigin()
        => new(_trayRoomId, _cache.FindRoom(_trayRoomId) ?? _trayRoom, _forgetCounts.GetValueOrDefault(_trayRoomId));

    // Null when nothing may be added any more: the room was left or deleted, the workspace is closed, or the room
    // was switched away from while drafts are not kept. A room missing from a reloaded list keeps its rules.
    private ConversationRoomItem? FindAttachmentRoom(AttachmentOrigin origin)
        => _disposed
            || _forgetCounts.GetValueOrDefault(origin.RoomId) != origin.ForgetCount
            || (origin.RoomId != _trayRoomId && !_preferences.Current.AutoRestoreDrafts)
                ? null
                : _cache.FindRoom(origin.RoomId) ?? origin.Room;

    // The rules of the room the file goes to, which need not be the open one.
    private bool RefuseAttachment(ConversationRoomItem room, PickedMediaFile file)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            return false;
        }

        ComposerMode mode = room.RoomId == _trayRoomId
            ? this.ActiveComposerMode
            : (_draftStore.TryGet(room.RoomId, out RoomDraftState? draft) && draft is not null ? draft.Mode : ComposerMode.PublicReply);
        if (ComposerAttachmentPolicy.RefusalKey(room.ExternalChannel, mode == ComposerMode.InternalNote, file) is not string refusal)
        {
            return false;
        }

        _omnichannel.ShowError(OmnichannelAction.Attachment, room.RoomId, _loc.Get(refusal));
        return true;
    }

    private void AddPendingAttachment(Guid roomId, PendingAttachmentItemViewModel item)
    {
        if (roomId != _trayRoomId)
        {
            _draftStore.AddAttachment(roomId, item);
            return;
        }

        this.PendingAttachments.Add(item);
        this.NotifyPendingAttachmentsChanged();
    }

    // The tray holds the open room's files; the others wait in the draft store until their room is opened again.
    private void ShowAttachmentsOfRoom(Guid roomId)
    {
        if (roomId == _trayRoomId)
        {
            _trayRoom = _cache.FindRoom(roomId) ?? _trayRoom;
            return;
        }

        if (_preferences.Current.AutoRestoreDrafts)
        {
            foreach (PendingAttachmentItemViewModel item in this.PendingAttachments)
            {
                _draftStore.AddAttachment(_trayRoomId, item);
            }
        }

        _trayRoomId = roomId;
        _trayRoom = _cache.FindRoom(roomId);
        this.PendingAttachments.ReplaceAll(_draftStore.TakeAttachments(roomId));
        this.NotifyPendingAttachmentsChanged();
    }

    /// <summary>Localized refusal notice while the composer text resolves to more distinct mentions than one message may carry; empty otherwise.</summary>
    public string MentionLimitText => _mentions.LimitText(this.ComposerText, _cache.ActiveMembers, _session.Account.MemberId, _room.IsGroupOrChannel && !_room.IsOmnichannelRoom, _loc);

    private readonly Func<Task<IReadOnlyList<PickedMediaFile>>>? _clipboardMediaProvider;

    private readonly Func<bool, Task>? _captureScreenRequested;

    private readonly ComposerMentionTracker _mentions = new();

    private readonly ComposerMentionDraft _channelMentions = new();

    private readonly Func<Task<string?>>? _clipboardTextProvider;

    private bool _lastSentTypingState;

    private Guid _lastTypingRoomId;

    private Guid _trayRoomId;

    private ConversationRoomItem? _trayRoom;

    // How often each room was left or deleted, so that an add started before that is dropped.
    private readonly Dictionary<Guid, int> _forgetCounts = [];

    private readonly record struct AttachmentOrigin(Guid RoomId, ConversationRoomItem? Room, int ForgetCount);

    private bool _disposed;

    private string _dismissedClipboardUrl = string.Empty;

    /// <summary>Raised when the View should focus the composer input and move the caret to the end.</summary>
    public event Action? FocusComposerRequested;

    /// <summary>Tabbed Sticker &amp; Emoji picker controller for the composer.</summary>
    public ComposerEmojiPickerViewModel StickerEmojiPicker { get; }

    /// <summary>Create Poll modal controller.</summary>
    public CreatePollModalViewModel PollModal { get; }

    /// <summary>Quick-reply library: toolbar flyout list, search and create/edit/delete editor.</summary>
    public QuickReplyLibraryViewModel QuickReplyLibrary { get; }

    /// <summary>Gets the @mention participant picker for omnichannel group conversations.</summary>
    public ChannelMentionPickerViewModel ChannelMentionPicker { get; }

    /// <summary>Caret index in <see cref="ComposerText"/> as pushed by the view; <see cref="int.MaxValue"/> means end of text.</summary>
    public int ComposerCaretIndex { get; set; } = int.MaxValue;

    private bool IsChannelMentionComposerState
        => _room.IsOmnichannelRoom
            && !this.IsInternalNoteMode
            && this.ActiveQuoteReply is null
            && this.PendingAttachments.Count == 0
            && !this.IsSendBlocked;

    /// <summary>Quick Reminder/Note composer-tool modal.</summary>
    public QuickBoardModalViewModel QuickBoardModal { get; }

    /// <summary>Send Contact Card composer-tool modal.</summary>
    public SendContactModalViewModel SendContactModal { get; }

    /// <summary>Queued images or files staged in the composer tray.</summary>
    public ObservableRangeList<PendingAttachmentItemViewModel> PendingAttachments { get; } = [];

    /// <summary>Quick replies shown in the omnichannel details drawer.</summary>
    public ObservableRangeList<QuickReplyTemplate> DrawerQuickReplies { get; } = [];

    /// <summary>Autocomplete suggestions for <c>@</c> mentions or <c>/</c> quick replies.</summary>
    public ObservableRangeList<ComposerSuggestionItemViewModel> Suggestions { get; } = [];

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

    /// <summary>True while the composer autocomplete popup is open.</summary>
    [ObservableProperty]
    public partial bool HasSuggestions { get; set; }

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

    /// <summary>When <see langword="true"/>, Enter sends messages; when <see langword="false"/>, Ctrl+Enter sends.</summary>
    [ObservableProperty]
    public partial bool SendOnEnter { get; set; } = true;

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
    public bool IsMobileToolsPanelVisible => _navigation.IsCompactLayout && this.IsMobileToolsOpen;

    /// <summary>True when the mobile inline quick-replies drawer should be visible.</summary>
    public bool IsMobileQuickRepliesPanelVisible => _navigation.IsCompactLayout && this.IsMobileQuickRepliesOpen;

    /// <summary>True when the mobile inline sticker/emoji drawer should be visible.</summary>
    public bool IsMobileStickerPanelVisible => _navigation.IsCompactLayout && this.IsMobileStickerOpen;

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
            && ComposerLimits.BodyFits(text, _room.IsOmnichannelRoom, this.IsInternalNoteMode)
            && (!string.IsNullOrWhiteSpace(text) || this.PendingAttachments.Count > 0)
            && string.IsNullOrEmpty(_mentions.LimitText(text, _cache.ActiveMembers, _session.Account.MemberId, _room.IsGroupOrChannel && !_room.IsOmnichannelRoom, _loc));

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
                : (_room.IsOmnichannelRoom
                    ? _loc.Get("ComposerOmnichannelReplyPlaceholder")
                    : _loc.Format("ComposerPublicPlaceholder", _room.ActiveRoomTitle).Trim()));

    /// <summary>Localized send button label.</summary>
    public string SendButtonLabel
        => this.IsInternalNoteMode
            ? _loc.Get("SaveNoteActionLabel")
            : _loc.Get("SendActionLabel");
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Sends the current composer text (or internal note) and clears the draft.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendMessageAsync(CancellationToken ct)
    {
        if (!this.CanSendMessage)
        {
            return;
        }

        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly)
        {
            return;
        }

        List<PendingAttachmentItemViewModel> queued = [.. this.PendingAttachments];
        string normalizedBody = VietnameseTextFolder.NormalizeForSend(this.ComposerText);
        if (string.IsNullOrEmpty(normalizedBody) && queued.Count == 0)
        {
            return;
        }

        if (_prefs.EnableEmojiShortcuts)
        {
            normalizedBody = EmojiShortcutExpander.Expand(normalizedBody);
        }

        Guid clientMsgId = Guid.CreateVersion7();
        QuoteReplyPreview? quote = this.ActiveQuoteReply;
        bool isNote = this.IsInternalNoteMode;
        List<Guid> mentions = [.. _pendingMentionIds];
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            ConversationMemberItem member = _cache.ActiveMembers[i];
            if (member.MemberId == Guid.Empty || string.IsNullOrWhiteSpace(member.DisplayName))
            {
                continue;
            }

            if (normalizedBody.Contains("@" + member.DisplayName, StringComparison.OrdinalIgnoreCase)
                && !mentions.Contains(member.MemberId))
            {
                mentions.Add(member.MemberId);
            }
        }

        this.ComposerText = string.Empty;
        this.PendingAttachments.Clear();
        this.NotifyPendingAttachmentsChanged();
        this.ActiveQuoteReply = null;
        this.HasSuggestions = false;
        this.Suggestions.Clear();
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
        _pendingMentionIds.Clear();
        _draftStore.Remove(room.RoomId);
        _ = _session.SaveDraftAsync(room.RoomId, null, CancellationToken.None);

        if (queued.Count == 0)
        {
            ChatMessageItem sent = await _session
                .SendMessageAsync(room.RoomId, clientMsgId, normalizedBody, quote, isNote, mentions, ct)
                .ConfigureAwait(true);
            if (sent.DeliveryState == MessageDeliveryState.Failed && room.IsStranger)
            {
                _strangerMessageBlocked = true;
                this.OnPropertyChanged(nameof(this.StrangerBannerText));
            }
            else
            {
                this.AppendOrReplaceMessage(room.RoomId, sent);
            }
        }
        else
        {
            for (int i = 0; i < queued.Count; i++)
            {
                PendingAttachmentItemViewModel item = queued[i];
                Guid itemClientId = i == 0 ? clientMsgId : Guid.CreateVersion7();
                string itemBody = i == 0 ? normalizedBody : string.Empty;
                QuoteReplyPreview? itemQuote = i == 0 ? quote : null;

                ChatMessageItem sent = item.File is not null
                    ? await _session
                        .SendAttachmentMessageAsync(room.RoomId, itemClientId, item.File, itemBody, itemQuote, ct)
                        .ConfigureAwait(true)
                    : await _session
                        .SendMessageAsync(
                            room.RoomId,
                            itemClientId,
                            string.IsNullOrEmpty(itemBody) ? item.FileName : itemBody,
                            itemQuote,
                            isNote,
                            i == 0 ? mentions : [],
                            ct)
                        .ConfigureAwait(true);

                if (sent.Attachment is null)
                {
                    sent = sent with { Attachment = item.Preview };
                }

                this.AppendOrReplaceMessage(room.RoomId, sent);
            }
        }

        this.ScrollToBottomRequested?.Invoke();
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

    /// <summary>Attaches a captured screenshot preview to the active composer queue.</summary>
    public void AttachCapturedScreenshot(ChatAttachmentPreview preview, PickedMediaFile? file = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.PendingAttachments.Add(new PendingAttachmentItemViewModel(preview, file, this.RemovePendingAttachment));
        this.NotifyPendingAttachmentsChanged();
    }

    /// <summary>Attempts to paste clipboard images or files into the pending attachments tray.</summary>
    public async Task<bool> TryPasteMediaFromClipboardAsync()
    {
        if (!this.IsComposerVisible || _clipboardMediaProvider is null)
        {
            return false;
        }

        IReadOnlyList<PickedMediaFile> media = await _clipboardMediaProvider().ConfigureAwait(true);
        if (media.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < media.Count; i++)
        {
            PickedMediaFile file = media[i];
            bool isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            this.StagePickedFile(file, isImage);
        }

        return true;
    }

    /// <summary>Inspects the clipboard for an HTTP/HTTPS URL when <see cref="UserPreferences.SuggestClipboardLinks"/> is enabled.</summary>
    public async Task RefreshClipboardSuggestionAsync()
    {
        if (!_prefs.SuggestClipboardLinks || !this.IsComposerVisible || _clipboardTextProvider is null)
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

    [RelayCommand]
    private void TriggerQuickReplyPopup()
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.ComposerText = "/";
        this.UpdateSuggestions("/", forceQuickReplies: true);
        this.FocusComposerRequested?.Invoke();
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

    [RelayCommand]
    private void OpenQuickReminderModal()
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.IsMobileToolsOpen = false;
        this.IsQuickBoardReminder = true;
        this.QuickBoardTitle = string.Empty;
        this.QuickBoardContent = string.Empty;
        this.IsQuickBoardModalOpen = true;
    }

    [RelayCommand]
    private void OpenQuickNoteModal()
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.IsMobileToolsOpen = false;
        this.IsQuickBoardReminder = false;
        this.QuickBoardTitle = string.Empty;
        this.QuickBoardContent = string.Empty;
        this.IsQuickBoardModalOpen = true;
    }

    [RelayCommand]
    private void CloseQuickBoardModal() => this.IsQuickBoardModalOpen = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmQuickBoardItemAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        string title = (this.QuickBoardTitle ?? string.Empty).Trim();
        string content = (this.QuickBoardContent ?? string.Empty).Trim();
        if (room is null || (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(content)))
        {
            return;
        }

        Nx.Contracts.Chat.RoomBoardItemKind kind = this.IsQuickBoardReminder
            ? Nx.Contracts.Chat.RoomBoardItemKind.Reminder
            : Nx.Contracts.Chat.RoomBoardItemKind.Note;
        DateTimeOffset? dueAt = this.IsQuickBoardReminder ? _time.GetUtcNow().AddHours(2) : null;
        (Nx.Contracts.Common.OpStatus status, RoomBoardEntryItem? item) = await _session
            .UpsertRoomBoardItemAsync(Guid.Empty, room.RoomId, kind, title, content, dueAt, isPinned: true)
            .ConfigureAwait(true);

        this.IsQuickBoardModalOpen = false;
        if (status == Nx.Contracts.Common.OpStatus.Ok && item is not null)
        {
            await this.ReloadBoardItemsAsync(room.RoomId).ConfigureAwait(true);
            string summary = string.IsNullOrEmpty(title) ? content : (string.IsNullOrEmpty(content) ? title : $"{title} — {content}");
            await this.SendPlainMessageDirectAsync(summary).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenSendContactModalAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.IsMobileToolsOpen = false;

        IReadOnlyList<ConversationMemberItem> directory = await _session.LoadOrganizationDirectoryAsync(ct).ConfigureAwait(true);
        List<DirectoryMemberItemViewModel> candidates = new(directory.Count);
        for (int i = 0; i < directory.Count; i++)
        {
            ConversationMemberItem m = directory[i];
            candidates.Add(new DirectoryMemberItemViewModel(
                m.MemberId,
                m.DisplayName,
                m.RoleLabel,
                m.AvatarColorIndex,
                m.IsOnline,
                this.SendContactCardCoreAsync));
        }

        this.ContactCardCandidates.ReplaceAll(candidates);
        this.IsSendContactOpen = true;
    }

    [RelayCommand]
    private void CloseSendContactModal() => this.IsSendContactOpen = false;

    private async Task SendContactCardCoreAsync(Guid memberId)
    {
        DirectoryMemberItemViewModel? chosen = null;
        for (int i = 0; i < this.ContactCardCandidates.Count; i++)
        {
            if (this.ContactCardCandidates[i].MemberId == memberId)
            {
                chosen = this.ContactCardCandidates[i];
                break;
            }
        }

        this.IsSendContactOpen = false;
        if (chosen is null)
        {
            return;
        }

        string cardBody = string.IsNullOrWhiteSpace(chosen.Subtitle)
            ? $"{_loc.ContactCardPrefix} {chosen.DisplayName}"
            : $"{_loc.ContactCardPrefix} {chosen.DisplayName} ({chosen.Subtitle})";
        await this.SendPlainMessageDirectAsync(cardBody).ConfigureAwait(true);
    }

    private async Task SendPlainMessageDirectAsync(string body)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly || this.IsSendBlocked || string.IsNullOrWhiteSpace(body))
        {
            return;
        }

        ChatMessageItem sent = await _session
            .SendMessageAsync(room.RoomId, Guid.CreateVersion7(), body.Trim(), null, this.IsInternalNoteMode, [])
            .ConfigureAwait(true);
        this.AppendOrReplaceMessage(room.RoomId, sent);
        this.ScrollToBottomRequested?.Invoke();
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
        this.IsMobileQuickRepliesOpen = false;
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

    private void StartQuoteReply(Guid messageId, Guid senderId, string authorName, string body)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        string snippet = body.Length > 80 ? body[..80] + "…" : body;
        this.ActiveQuoteReply = new QuoteReplyPreview(messageId, authorName, snippet);

        if (this.IsGroupOrChannel
            && !this.IsOmnichannelRoom
            && senderId != Guid.Empty
            && senderId != this.Account.MemberId
            && !string.IsNullOrWhiteSpace(authorName))
        {
            string mentionToken = "@" + authorName.Trim();
            if (!this.ComposerText.Contains(mentionToken, StringComparison.OrdinalIgnoreCase))
            {
                this.ComposerText = string.IsNullOrWhiteSpace(this.ComposerText)
                    ? mentionToken + " "
                    : mentionToken + " " + this.ComposerText;
            }

            if (!_pendingMentionIds.Contains(senderId))
            {
                _pendingMentionIds.Add(senderId);
            }
        }

        this.FocusComposerRequested?.Invoke();
    }

    private void UpdateTypingState()
    {
        bool shouldBeTyping = _prefs.SendTypingIndicator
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

    private void UpdateSuggestions(string? text, bool forceQuickReplies = false)
    {
        List<ComposerSuggestionItemViewModel> matches = ComposerAutocompleteEngine.BuildSuggestions(
            text,
            this.IsOmnichannelRoom || forceQuickReplies,
            _prefs.EnableQuickReplySuggestions || forceQuickReplies,
            _prefs.EnableMentionSuggestions,
            _cache.QuickReplies,
            _cache.ActiveMembers);

        if (matches.Count == 0)
        {
            this.HasSuggestions = false;
            this.Suggestions.Clear();
            return;
        }

        this.Suggestions.ReplaceAll(matches);
        this.HasSuggestions = true;
    }

    private void SaveActiveDraft()
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        if (!_prefs.AutoRestoreDrafts)
        {
            _draftStore.Remove(this.ActiveRoomId);
            return;
        }

        _draftStore.Save(this.ActiveRoomId, this.ComposerText, this.ActiveQuoteReply, this.ActiveComposerMode);
        RoomDraftState? persisted = _draftStore.TryGet(this.ActiveRoomId, out RoomDraftState? current) ? current : null;
        _ = _session.SaveDraftAsync(this.ActiveRoomId, persisted, CancellationToken.None);
        this.RefreshConversationList();
    }

    private void RestoreDraftForRoom(Guid roomId)
    {
        if (_prefs.AutoRestoreDrafts && _draftStore.TryGet(roomId, out RoomDraftState? draft) && draft is not null)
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
}

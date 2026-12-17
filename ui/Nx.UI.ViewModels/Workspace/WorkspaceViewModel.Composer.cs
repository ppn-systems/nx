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
            normalizedBody = EmojiShortcutExpander.Expand(normalizedBody);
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
        _draftStore.Remove(room.RoomId);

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

    private void StartQuoteReply(Guid messageId, string authorName, string body)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        string snippet = body.Length > 80 ? body[..80] + "…" : body;
        this.ActiveQuoteReply = new QuoteReplyPreview(messageId, authorName, snippet);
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
        List<ComposerSuggestionItemViewModel> matches = ComposerAutocompleteEngine.BuildSuggestions(
            text,
            this.IsOmnichannelRoom,
            _enableQuickReplySuggestions,
            _enableMentionSuggestions,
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

        if (!_autoRestoreDrafts)
        {
            _draftStore.Remove(this.ActiveRoomId);
            return;
        }

        _draftStore.Save(this.ActiveRoomId, this.ComposerText, this.ActiveQuoteReply, this.ActiveComposerMode);
        this.RefreshConversationList();
    }

    private void RestoreDraftForRoom(Guid roomId)
    {
        if (_autoRestoreDrafts && _draftStore.TryGet(roomId, out RoomDraftState? draft) && draft is not null)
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

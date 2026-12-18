// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private MessageMediaHydrator? _mediaHydrator;
    private bool _mediaRebuildPending;

    /// <summary>True when the Message Details modal overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsMessageDetailsOpen { get; set; }

    /// <summary>Sender display name shown in the Message Details modal.</summary>
    [ObservableProperty]
    public partial string MessageDetailsSenderName { get; set; } = string.Empty;

    /// <summary>Conversation title shown in the Message Details modal.</summary>
    [ObservableProperty]
    public partial string MessageDetailsRoomTitle { get; set; } = string.Empty;

    /// <summary>Formatted timestamp shown in the Message Details modal.</summary>
    [ObservableProperty]
    public partial string MessageDetailsSentAt { get; set; } = string.Empty;

    /// <summary>Localized delivery status shown in the Message Details modal.</summary>
    [ObservableProperty]
    public partial string MessageDetailsStatus { get; set; } = string.Empty;

    /// <summary>Message body preview shown in the Message Details modal.</summary>
    [ObservableProperty]
    public partial string MessageDetailsBody { get; set; } = string.Empty;

    /// <summary>Closes the Message Details modal.</summary>
    [RelayCommand]
    private void CloseMessageDetails() => this.IsMessageDetailsOpen = false;

    /// <summary>Scrolls to the bottom of the timeline and clears the floating pill.</summary>
    [RelayCommand]
    private async Task ScrollToBottomAsync()
    {
        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
        this.ScrollToBottomRequested?.Invoke();

        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null)
        {
            await this.MarkRoomReadIfNeededAsync(room).ConfigureAwait(true);
        }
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

    /// <summary>Updates scroll bottom state from the View's <c>ScrollChanged</c> handler.</summary>
    public void UpdateScrollAtBottom(bool isAtBottom)
    {
        this.IsAtBottom = isAtBottom;
        if (isAtBottom && this.FloatingNewMessageCount > 0)
        {
            this.FloatingNewMessageCount = 0;
        }
    }

    private void RebuildTimeline(ConversationRoomItem room)
    {
        if (!_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            this.TimelineEntries.Clear();
            return;
        }

        List<string> knownMentionNames = new(_cache.ActiveMembers.Count + 1);
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            knownMentionNames.Add(_cache.ActiveMembers[i].DisplayName);
        }

        if (!string.IsNullOrWhiteSpace(this.Account.DisplayName))
        {
            knownMentionNames.Add(this.Account.DisplayName);
        }

        List<TimelineEntryViewModel> entries = TimelineEntryProjector.Project(
            room,
            messages,
            _time.GetUtcNow(),
            _loc,
            _prefs.AutoPreloadMediaOnSync,
            _cache.ManuallyLoadedAttachments,
            this.ToggleReactionCoreAsync,
            this.StartQuoteReply,
            this.JumpToMessage,
            _cache.MarkAttachmentLoaded,
            this.GetAdminSenderIdSet(),
            this.TogglePinMessageCoreAsync,
            this.DownloadAttachmentAsync,
            _onOpenMemberProfile,
            knownMentionNames,
            _cache.StarredMessages,
            this.OpenShareMessageModalCore,
            this.CopyMessageTextCoreAsync,
            this.ToggleStarMessageCore,
            this.ViewMessageDetailsCore,
            this.DeleteMessageForMeCore,
            this.OpenPhotoViewer,
            room.AvatarBytes ?? this.ActiveRoomAvatarBytes,
            () => this.AddMembersModal.OpenCommand.Execute(null),
            this.DownloadMessageAttachmentAsync,
            this.OpenAttachmentFolderAsync,
            msgId => _cache.TryGetSavedAttachmentPath(msgId, out string? saved) ? saved : null,
            _session.IsObjectCachedLocally);

        this.TimelineEntries.ReplaceAll(entries);

        _mediaHydrator ??= new MessageMediaHydrator(_session, _dispatcher);
        _mediaHydrator.Hydrate(room.RoomId, messages, _prefs.AutoPreloadMediaOnSync, this.OnMessageMediaBytesReady);
    }

    private void OnMessageMediaBytesReady(Guid roomId, Guid messageId, byte[] bytes, bool loadedFromDisk)
    {
        if (_disposed || !_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return;
        }

        bool updated = false;
        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.MessageId == messageId && msg.Attachment is { } att)
            {
                messages[i] = msg with { Attachment = att with { ImageBytes = bytes } };
                updated = true;
                break;
            }
        }

        if (!updated)
        {
            return;
        }

        if (loadedFromDisk)
        {
            // Cached images always show, even when auto-preload is off; network downloads never override the preference.
            _cache.MarkAttachmentLoaded(messageId);
        }

        if (roomId != this.ActiveRoomId || _mediaRebuildPending)
        {
            return;
        }

        _mediaRebuildPending = true;
        _dispatcher.Post(() =>
        {
            _mediaRebuildPending = false;
            if (_disposed)
            {
                return;
            }

            ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
            if (room is not null)
            {
                this.RebuildTimeline(room);
            }
        });
    }

    private Task CopyMessageTextCoreAsync(string text)
    {
        if (_clipboardTextWriter is null || string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        return _clipboardTextWriter(text);
    }

    private void ToggleStarMessageCore(Guid messageId)
    {
        _ = _cache.ToggleMessageStarred(messageId);
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }
    }

    private void ViewMessageDetailsCore(ChatMessageItem message)
    {
        ConversationRoomItem? room = _cache.FindRoom(message.RoomId);
        this.MessageDetailsSenderName = message.SenderName;
        this.MessageDetailsRoomTitle = room?.Title ?? this.ActiveRoomTitle;
        this.MessageDetailsSentAt = message.CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        this.MessageDetailsStatus = message.DeliveryState == MessageDeliveryState.Seen
            ? _loc.MessageStatusSeen
            : _loc.MessageStatusDelivered;
        this.MessageDetailsBody = message.IsRecalled
            ? _loc.Get("MessageRecalledTombstone")
            : (!string.IsNullOrWhiteSpace(message.Body) ? message.Body : (message.Attachment?.FileName ?? string.Empty));
        this.IsMessageDetailsOpen = true;
    }

    private void DeleteMessageForMeCore(Guid messageId)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (_cache.RemoveMessageLocal(room.RoomId, messageId, _loc))
        {
            this.RebuildTimeline(room);
            this.RebuildSharedMediaCollections(room);
            this.RefreshConversationList();
        }
    }

    private void OpenShareMessageModalCore(ChatMessageItem message)
    {
        List<ConversationLabelItem> labels = new(this.Labels.Items.Count);
        for (int i = 0; i < this.Labels.Items.Count; i++)
        {
            ConversationLabelOptionViewModel item = this.Labels.Items[i];
            labels.Add(new ConversationLabelItem
            {
                LabelId = item.LabelId,
                Name = item.Name,
                ColorIndex = (byte)item.ColorIndex,
                SortOrder = item.SortOrder,
                RoomIds = item.RoomIds,
            });
        }

        this.ShareModal.Open(message, _cache.Rooms, labels);
    }

    private async Task ForwardMessageToRoomsCoreAsync(
        ChatMessageItem sourceMessage,
        IReadOnlyList<Guid> targetRoomIds,
        string descriptionText)
    {
        string forwardedBody = !string.IsNullOrWhiteSpace(sourceMessage.Body)
            ? sourceMessage.Body
            : (sourceMessage.Attachment?.FileName ?? string.Empty);

        for (int i = 0; i < targetRoomIds.Count; i++)
        {
            Guid targetRoomId = targetRoomIds[i];
            if (!string.IsNullOrWhiteSpace(forwardedBody))
            {
                ChatMessageItem sent = await _session.SendMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    forwardedBody,
                    quoteReply: null,
                    isInternalNote: false,
                    mentionIds: []).ConfigureAwait(true);
                this.AppendOrReplaceMessage(targetRoomId, sent);
            }

            if (!string.IsNullOrWhiteSpace(descriptionText))
            {
                ChatMessageItem note = await _session.SendMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    descriptionText,
                    quoteReply: null,
                    isInternalNote: false,
                    mentionIds: []).ConfigureAwait(true);
                this.AppendOrReplaceMessage(targetRoomId, note);
            }
        }
    }

    private void JumpToMessage(Guid targetMessageId)
    {
        if (targetMessageId == Guid.Empty)
        {
            return;
        }

        if (this.IsCompactLayout)
        {
            this.IsMobileDetailsOpen = false;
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

        _cache.UpdateMessageReactions(roomId, messageId, updated);

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is not null && this.ActiveRoomId == roomId)
        {
            this.RebuildTimeline(room);
        }
    }

    private void AppendOrReplaceMessage(Guid roomId, ChatMessageItem message)
    {
        (bool isNewMessage, string roomTitle, bool isRoomMuted) = _cache.AppendOrReplaceMessage(
            roomId,
            message,
            this.ActiveRoomId,
            this.IsAtBottom,
            _loc);

        this.RefreshConversationList();

        if (isNewMessage && !message.IsMine && !isRoomMuted)
        {
            _onIncomingNotificationCandidate?.Invoke(roomId, roomTitle, message.SenderName);
        }

        if (this.ActiveRoomId == roomId)
        {
            ConversationRoomItem? updatedRoom = _cache.FindRoom(roomId);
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
        if (_cache.UpdateRoomReadState(roomId, lastReadSeq, mentionCount))
        {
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
}

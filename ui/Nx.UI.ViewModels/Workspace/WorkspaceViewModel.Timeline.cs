// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Scrolls to the bottom of the timeline and clears the floating pill.</summary>
    [RelayCommand]
    private async Task ScrollToBottomAsync()
    {
        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
        this.ScrollToBottomRequested?.Invoke();

        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null && (room.UnreadCount > 0 || room.MentionCount > 0))
        {
            if (_sendReadReceipts)
            {
                await _session.MarkReadAsync(room.RoomId, room.LastSeq).ConfigureAwait(true);
            }

            this.UpdateRoomReadStateLocal(room.RoomId, room.LastSeq, 0);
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

        List<TimelineEntryViewModel> entries = TimelineEntryProjector.Project(
            room,
            messages,
            _time.GetUtcNow(),
            _loc,
            _autoPreloadMediaOnSync,
            _cache.ManuallyLoadedAttachments,
            this.ToggleReactionCoreAsync,
            this.StartQuoteReply,
            this.JumpToMessage,
            _cache.MarkAttachmentLoaded);

        this.TimelineEntries.ReplaceAll(entries);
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

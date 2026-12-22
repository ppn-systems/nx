// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private MessageMediaHydrator? _mediaHydrator;
    private bool _mediaRebuildPending;

    /// <summary>Scrolls to the bottom of the timeline and clears the floating pill.</summary>
    [RelayCommand]
    private async Task ScrollToBottomAsync()
    {
        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
        this.ScrollToBottomRequested?.Invoke();

        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null)
        {
            await this.MarkRoomReadIfNeededAsync(room).ConfigureAwait(true);
        }
    }

    /// <summary>Jumps to the pinned message in the active timeline.</summary>
    [RelayCommand]
    private void JumpToPinnedMessage()
    {
        if (this.Room.PinnedBannerMessageId != Guid.Empty)
        {
            this.JumpToMessage(this.Room.PinnedBannerMessageId);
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

        IReadOnlyDictionary<Guid, string> mentionDirectory = MentionSpanResolver.BuildDirectory(_cache.ActiveMembers, this.Account.MemberId, this.Account.DisplayName);

        List<TimelineEntryViewModel> entries = TimelineEntryProjector.Project(
            room,
            this.Room.Presence.ApplySeen(room, messages),
            _time.GetUtcNow(),
            _loc,
            _preferences.Current.AutoPreloadMediaOnSync,
            _cache.ManuallyLoadedAttachments,
            this.ToggleReactionCoreAsync,
            this.StartQuoteReply, this.JumpToMessage, _cache.MarkAttachmentLoaded, this.GetAdminSenderIdSet(), this.TogglePinMessageCoreAsync, this.DownloadAttachmentAsync,
            _onOpenMemberProfile, mentionDirectory, _cache.StarredMessages, this.OpenShareMessageModalCore, this.CopyMessageTextCoreAsync, this.ToggleStarMessageCore,
            this.MessageDetails.Show, this.DeleteMessageForMeCore, this.OpenPhotoViewer, room.AvatarBytes ?? this.Room.ActiveRoomAvatarBytes,
            () => this.Room.AddMembersModal.OpenCommand.Execute(null), this.DownloadMessageAttachmentAsync, this.OpenAttachmentFolderAsync,
            msgId => _cache.TryGetSavedAttachmentPath(msgId, out string? saved) ? saved : null,
            _session.IsObjectCachedLocally, id => _session.DownloadObjectBytesAsync(id), _videoPlayback, this.MessageActions.BeginEdit, this.MessageActions.BeginRecall, this.Room.Presence.SeenByLabel, this.OpenAttachmentAsync, new RecallAuthority(this.CustomerInfo.CanHandleOmnichannel, this.CustomerInfo.CanAssignOmnichannel));

        this.TimelineEntries.ReplaceAll(entries);

        _mediaHydrator ??= new MessageMediaHydrator(_session, _dispatcher);
        _mediaHydrator.Hydrate(room.RoomId, messages, _preferences.Current.AutoPreloadMediaOnSync, this.OnMessageMediaBytesReady);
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

        if (roomId != this.Room.ActiveRoomId || _mediaRebuildPending)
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

            ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
            if (room is not null)
            {
                this.RebuildTimeline(room);
            }
        });
    }

    private Task CopyMessageTextCoreAsync(string text)
    {
        if (_clipboardTextWriter is null || string.IsNullOrWhiteSpace(text) || this.Room.IsRoomSharingBlocked(this.Room.ActiveRoomId))
        {
            return Task.CompletedTask;
        }

        return _clipboardTextWriter(text);
    }

    private void ToggleStarMessageCore(Guid messageId)
    {
        _ = _cache.ToggleMessageStarred(messageId);
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }
    }

    private void DeleteMessageForMeCore(Guid messageId)
        => _ = this.DeleteMessageForMeAsync(messageId);

    private async Task DeleteMessageForMeAsync(Guid messageId)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        OpStatus status = await _session.HideMessageForMeAsync(room.RoomId, messageId).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        if (_cache.RemoveMessageLocal(room.RoomId, messageId, _loc))
        {
            this.RebuildTimeline(room);
            this.SharedMedia.Rebuild(room.RoomId);
            this.RefreshConversationList();
        }
    }

    private void OpenShareMessageModalCore(ChatMessageItem message)
    {
        if (this.Room.IsRoomSharingBlocked(message.RoomId))
        {
            return;
        }

        List<ConversationLabelItem> labels = new(this.ConversationList.Labels.Items.Count);
        for (int i = 0; i < this.ConversationList.Labels.Items.Count; i++)
        {
            ConversationLabelOptionViewModel item = this.ConversationList.Labels.Items[i];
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
        if (this.Room.IsRoomSharingBlocked(sourceMessage.RoomId))
        {
            return;
        }

        ChatAttachmentPreview? attachment = sourceMessage.Attachment is { ObjectId: var objectId } && objectId != Guid.Empty
            ? sourceMessage.Attachment
            : null;
        bool sourceIsInternal = _cache.FindRoom(sourceMessage.RoomId) is { ExternalChannel: null };
        string caption = sourceMessage.Body ?? string.Empty;

        for (int i = 0; i < targetRoomIds.Count; i++)
        {
            Guid targetRoomId = targetRoomIds[i];
            bool targetIsInternal = _cache.FindRoom(targetRoomId) is { ExternalChannel: null };
            if (attachment is not null && sourceIsInternal && targetIsInternal)
            {
                ChatMessageItem forwarded = await _session.ForwardAttachmentMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    attachment,
                    caption).ConfigureAwait(true);
                this.AppendOrReplaceMessage(targetRoomId, forwarded);
            }
            else
            {
                // Omnichannel objects are not forwardable files (the server rejects them): keep the text-only fallback.
                string forwardedBody = !string.IsNullOrWhiteSpace(caption) ? caption : (attachment?.FileName ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(forwardedBody))
                {
                    ChatMessageItem sent = await _session.SendMessageAsync(
                        targetRoomId,
                        Guid.CreateVersion7(),
                        forwardedBody,
                        quoteReply: null,
                        isInternalNote: false,
                        mentionIds: [],
                        mentionAll: false,
                        channelMentions: []).ConfigureAwait(true);
                    this.AppendOrReplaceMessage(targetRoomId, sent);
                }
            }

            if (!string.IsNullOrWhiteSpace(descriptionText))
            {
                ChatMessageItem note = await _session.SendMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    descriptionText,
                    quoteReply: null,
                    isInternalNote: false,
                    mentionIds: [],
                    mentionAll: false,
                    channelMentions: []).ConfigureAwait(true);
                this.AppendOrReplaceMessage(targetRoomId, note);
            }
        }
    }

    private void JumpToMessage(Guid targetMessageId) => _ = this.TryJumpToMessage(targetMessageId);

    private bool TryJumpToMessage(Guid targetMessageId)
    {
        MessageEntryViewModel? msg = targetMessageId == Guid.Empty
            ? null
            : this.TimelineEntries.OfType<MessageEntryViewModel>().FirstOrDefault(m => m.MessageId == targetMessageId);
        if (msg is null)
        {
            return false;
        }

        if (this.Navigation.IsCompactLayout)
        {
            this.Navigation.IsMobileDetailsOpen = false;
        }

        msg.IsHighlighted = true;
        this.ScrollToEntryRequested?.Invoke(msg);
        return true;
    }

    private async Task<bool> LoadMessageWindowAsync(Guid roomId, long roomSeq)
    {
        IReadOnlyList<ChatMessageItem> window = await _session.LoadMessageWindowAsync(roomId, roomSeq).ConfigureAwait(true);
        if (window.Count == 0 || _cache.FindRoom(roomId) is not { } room || !_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? current))
        {
            return false;
        }

        _cache.SetRoomMessages(roomId, [.. (current ?? []).UnionBy(window, static m => m.MessageId).OrderBy(static m => m.RoomSeq)]);
        this.RebuildTimeline(room);
        return true;
    }

    private async Task ToggleReactionCoreAsync(Guid roomId, Guid messageId, string emoji)
    {
        IReadOnlyList<ReactionSummaryItem> updated = await _session
            .ToggleReactionAsync(roomId, messageId, emoji)
            .ConfigureAwait(true);

        _cache.UpdateMessageReactions(roomId, messageId, updated);

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is not null && this.Room.ActiveRoomId == roomId)
        {
            this.RebuildTimeline(room);
        }
    }

    // The smallest non-zero RoomSeq of the cached rows (zero is the unsequenced own-send sentinel); negative after an earlier older-history load.
    private static long? OldestSequencedSeq(List<ChatMessageItem>? cached)
    {
        long? oldest = null;
        if (cached is not null)
        {
            for (int i = 0; i < cached.Count; i++)
            {
                long seq = cached[i].RoomSeq;
                if (seq != 0 && (oldest is null || seq < oldest))
                {
                    oldest = seq;
                }
            }
        }

        return oldest;
    }

    private Guid FirstCachedMessageId(Guid roomId)
        => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached) && cached is { Count: > 0 } ? cached[0].MessageId : Guid.Empty;

    // Older history was inserted above the reader: rebuild and keep the message that was first in view.
    private void ShowPrependedRows(Guid roomId, Guid previousFirstMessageId)
    {
        if (this.Room.ActiveRoomId != roomId || _cache.FindRoom(roomId) is not { } room)
        {
            return;
        }

        this.RebuildTimeline(room);
        MessageEntryViewModel? anchor = previousFirstMessageId == Guid.Empty
            ? null
            : this.TimelineEntries.OfType<MessageEntryViewModel>().FirstOrDefault(m => m.MessageId == previousFirstMessageId);
        if (anchor is not null)
        {
            this.ScrollToEntryRequested?.Invoke(anchor);
        }
    }

    /// <summary>Prepends loaded older history to the cache and keeps the reader where they were.</summary>
    private void ApplyOlderHistory(Guid roomId, IReadOnlyList<ChatMessageItem> older)
    {
        Guid previousFirst = this.FirstCachedMessageId(roomId);
        if (_cache.PrependOlderMessages(roomId, older))
        {
            this.ShowPrependedRows(roomId, previousFirst);
        }
    }

    private void AppendOrReplaceMessage(Guid roomId, ChatMessageItem message)
    {
        Guid previousFirst = message.RoomSeq < 0 ? this.FirstCachedMessageId(roomId) : Guid.Empty;
        bool replacesCachedRow = message.RoomSeq < 0
            && _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? existing)
            && existing is not null
            && existing.Exists(m => m.MessageId == message.MessageId);
        (bool isNewMessage, string roomTitle, bool isSuppressed) = _cache.AppendOrReplaceMessage(
            roomId,
            message,
            this.Room.ActiveRoomId,
            this.IsAtBottom,
            _loc);

        this.RefreshConversationList();

        if (isNewMessage && !message.IsMine && !isSuppressed)
        {
            _onIncomingNotificationCandidate?.Invoke(roomId, roomTitle, message.SenderName);
        }

        if (message.RoomSeq < 0)
        {
            if (replacesCachedRow)
            {
                // An edit, recall or reaction of an older row: show it in place, never move the reader.
                if (this.Room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } active)
                {
                    this.RebuildTimeline(active);
                }
            }
            else
            {
                this.ShowPrependedRows(roomId, previousFirst);
            }

            return;
        }

        if (this.Room.ActiveRoomId == roomId)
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

    private void ApplyPhotoReactions(Guid messageId, IReadOnlyList<ReactionSummaryItem> updated)
    {
        _cache.UpdateMessageReactions(this.Room.ActiveRoomId, messageId, updated);
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }
    }
}

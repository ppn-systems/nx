// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// How messages get into the held rows and onto the screen: an older page, a new or replaced message, a reload, a
/// loaded window.
/// </summary>
internal sealed class TimelineRowIntake(
    IWorkspaceSession session,
    RoomStateCache cache,
    ActiveRoomViewModel activeRoom,
    LocalizationService loc,
    NewMessageCounter arrivals,
    RoomReadMarker readMarker,
    RoomPhotoViewerAdapter photoViewer,
    MessageForwarder forwarder,
    IReadOnlyList<TimelineEntryViewModel> entries,
    Action<ConversationRoomItem> rebuild,
    Action<TimelineEntryViewModel> scrollToEntry,
    Action scrollToBottom,
    Action listInvalidated,
    Action<Guid, string, string>? onIncomingNotificationCandidate)
{
    /// <summary>
    /// Where the next older page of a room starts: the smallest non-zero RoomSeq of the held rows (zero is the
    /// unsequenced own-send sentinel), negative after an earlier older-history load; null when none is held.
    /// </summary>
    internal long? OldestSequencedSeq(Guid roomId)
    {
        _ = cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached);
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

    /// <summary>Takes in the messages around a room sequence; false when nothing was loaded.</summary>
    internal async Task<bool> LoadMessageWindowAsync(Guid roomId, long roomSeq)
    {
        IReadOnlyList<ChatMessageItem> window = await session.LoadMessageWindowAsync(roomId, roomSeq).ConfigureAwait(true);
        if (window.Count == 0 || cache.FindRoom(roomId) is not { } room || !cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? current))
        {
            return false;
        }

        cache.SetRoomMessages(roomId, [.. (current ?? []).UnionBy(window, static m => m.MessageId).OrderBy(static m => m.RoomSeq)]);
        rebuild(room);
        return true;
    }

    private Guid FirstCachedMessageId(Guid roomId)
        => cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached) && cached is { Count: > 0 } ? cached[0].MessageId : Guid.Empty;

    // Older history was inserted above the reader: rebuild and keep the message that was first in view.
    private void ShowPrependedRows(Guid roomId, Guid previousFirstMessageId)
    {
        if (activeRoom.ActiveRoomId != roomId || cache.FindRoom(roomId) is not { } room)
        {
            return;
        }

        rebuild(room);
        MessageEntryViewModel? anchor = previousFirstMessageId == Guid.Empty
            ? null
            : entries.OfType<MessageEntryViewModel>().FirstOrDefault(m => m.MessageId == previousFirstMessageId);
        if (anchor is not null)
        {
            scrollToEntry(anchor);
        }
    }

    /// <summary>Prepends loaded older history to the cache and keeps the reader where they were.</summary>
    internal void ApplyOlderHistory(Guid roomId, IReadOnlyList<ChatMessageItem> older)
    {
        Guid previousFirst = this.FirstCachedMessageId(roomId);
        if (cache.PrependOlderMessages(roomId, older))
        {
            this.ShowPrependedRows(roomId, previousFirst);
        }
    }

    /// <summary>Takes in a new message, or a new version of a held one.</summary>
    internal void AppendOrReplaceMessage(Guid roomId, ChatMessageItem message)
    {
        Guid previousFirst = message.RoomSeq < 0 ? this.FirstCachedMessageId(roomId) : Guid.Empty;
        bool replacesCachedRow = message.RoomSeq < 0
            && cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? existing)
            && existing is not null
            && existing.Exists(m => m.MessageId == message.MessageId);
        (bool isNewMessage, string roomTitle, bool isSuppressed) = cache.AppendOrReplaceMessage(
            roomId,
            message,
            readMarker.IsSeen(roomId) ? roomId : Guid.Empty,
            arrivals.IsAtBottom,
            loc);

        photoViewer.Refresh();
        forwarder.Refresh();
        listInvalidated();

        if (isNewMessage && !message.IsMine && !isSuppressed)
        {
            onIncomingNotificationCandidate?.Invoke(roomId, roomTitle, message.SenderName);
        }

        if (message.RoomSeq < 0)
        {
            if (replacesCachedRow)
            {
                // An edit, recall or reaction of an older row: show it in place, never move the reader.
                if (activeRoom.ActiveRoomId == roomId && cache.FindRoom(roomId) is { } active)
                {
                    rebuild(active);
                }
            }
            else
            {
                this.ShowPrependedRows(roomId, previousFirst);
            }

            return;
        }

        if (activeRoom.ActiveRoomId == roomId)
        {
            ConversationRoomItem? updatedRoom = cache.FindRoom(roomId);
            if (updatedRoom is not null)
            {
                rebuild(updatedRoom);
                if (arrivals.Arrive(message.IsMine))
                {
                    scrollToBottom();
                }
            }
        }
    }

    /// <summary>
    /// Shows the open room with its messages loaded again. The reader stays where they are; new messages below
    /// them are counted as pushed ones are.
    /// </summary>
    internal void ShowReloadedMessages(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> loaded,
        bool fromLocalStore,
        bool loadFailed)
    {
        // A reader at the end needs only the page; one reading further up keeps what is above it.
        int arrived = cache.ApplyReloadedMessages(room.RoomId, held, loaded, fromLocalStore || !arrivals.IsAtBottom, fromLocalStore, loadFailed);
        if (!loadFailed && !fromLocalStore)
        {
            photoViewer.PageLoaded(room.RoomId, loaded);
        }

        rebuild(room);
        for (int i = 0; i < arrived; i++)
        {
            _ = arrivals.Arrive(isMine: false);
        }

        if (arrivals.IsAtBottom)
        {
            scrollToBottom();
        }
    }
}

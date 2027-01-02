// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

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
    Action showStaleRows,
    Action<Guid, Action> keepPlace,
    Action<TimelineEntryViewModel> scrollToEntry,
    Action scrollToBottom,
    Action listInvalidated,
    Action<ArrivedMessage>? onIncomingNotificationCandidate,
    Action dropEnded,
    Func<Func<bool>> watchJump,
    Action leaveEnd,
    Action<Guid, string>? onDueReminderCandidate,
    Action<Guid, IReadOnlyList<ChatMessageItem>> removeRecalled)
{
    // The window around a found message ends a little after it: history is "strictly before" a sequence.
    private const int WindowLookahead = 20;
    private const int WindowSize = 40;

    /// <summary>
    /// Takes in the messages around a room sequence and returns the server's status, with <c>Gone</c> when the answer
    /// does not have <paramref name="messageId"/> or it was taken away since. An answer for a room that is no longer
    /// open, or after a newer jump started, changes nothing.
    /// </summary>
    internal async Task<(OpStatus Status, bool Gone)> LoadMessageWindowAsync(Guid roomId, long roomSeq, Guid messageId)
    {
        // An overseen room keeps its own audited read and asks for nothing more.
        if (cache.FindRoom(roomId) is { IsOverseeReadOnly: true })
        {
            return (OpStatus.Forbidden, false);
        }

        Func<bool> stays = watchJump();
        using RoomLoad load = cache.BeginLoad(roomId);
        long before = roomSeq + WindowLookahead;
        RoomHistoryPage page = await session.Search.LoadRoomHistoryAsync(roomId, before, WindowSize).ConfigureAwait(true);
        if (page.Status != OpStatus.Ok)
        {
            return (page.Status, page.Status == OpStatus.NotFound);
        }

        if (stays())
        {
            _ = this.TakeWindow(load, page, before);
        }

        return (page.Status, !load.Filter(page.Messages).Any(m => m.MessageId == messageId));
    }

    /// <summary>
    /// Takes in the messages around a message and shows it with <paramref name="show"/>. Returns the server's status,
    /// and <see cref="OpStatus.NotFound"/> with <c>Gone</c> when it answered that there is no such message. An answer
    /// that <paramref name="stays"/> turns down changes nothing and is <see cref="OpStatus.Ok"/>.
    /// </summary>
    internal async Task<(OpStatus Status, bool Gone)> LoadAroundAsync(Guid roomId, Guid messageId, Func<bool> stays, Func<bool> show)
    {
        using RoomLoad load = cache.BeginLoad(roomId);
        RoomHistoryPage page = await session.Search.LoadRoomHistoryAroundAsync(roomId, messageId, WindowSize).ConfigureAwait(true);
        if (!stays())
        {
            return (OpStatus.Ok, false);
        }

        if (page.Status != OpStatus.Ok)
        {
            return (page.Status, false);
        }

        bool shown = page.BeforeRoomSeq > 0 && this.TakeWindow(load, page, page.BeforeRoomSeq) && show();
        return shown ? (OpStatus.Ok, false) : (OpStatus.NotFound, true);
    }

    private bool TakeWindow(RoomLoad load, RoomHistoryPage page, long before)
    {
        Guid roomId = load.RoomId;
        if (activeRoom.ActiveRoomId != roomId
            || cache.FindRoom(roomId) is not { } room
            || !cache.HasLoadedMessages(roomId))
        {
            return false;
        }

        IReadOnlyList<ChatMessageItem> window = load.Filter(page.Messages);
        if (window.Count == 0)
        {
            return false;
        }

        // Before the rows change: a reader still counted as at the end would be taken back down to it.
        leaveEnd();
        _ = cache.AddHistory(roomId, window, page.HasMore ? window.Min(static m => m.RoomSeq) : long.MinValue, before);
        rebuild(room);
        return true;
    }

    /// <summary>
    /// Takes in a page of history and keeps the reader where they are. <paramref name="anchor"/> names the message
    /// next to which the rows go; <see cref="Guid.Empty"/> for the first one in view.
    /// </summary>
    /// <returns><see langword="true"/> when the reader has a message to see that was not shown before.</returns>
    internal bool ApplyHistory(Guid roomId, IReadOnlyList<ChatMessageItem> rows, long from, long before, Guid anchor)
    {
        // Before the page is taken in: what was pushed earlier is on screen already, not moved or brought by this page.
        showStaleRows();
        if (!cache.AddHistory(roomId, rows, from, before))
        {
            return false;
        }

        HashSet<object> shown = [.. entries.Select(static e => e.RowKey)];
        this.ShowKeepingPlace(roomId, anchor);
        return entries.Any(e => e is ITimelineMessageRow or SystemEventEntryViewModel && !shown.Contains(e.RowKey));
    }

    /// <summary>Records that nothing older than the held rows exists, and shows it.</summary>
    internal void ReachStart(Guid roomId)
    {
        cache.ReachStart(roomId);
        if (cache.FindCoverage(roomId) is { Paged: true })
        {
            this.ShowKeepingPlace(roomId, Guid.Empty);
        }
    }

    private void ShowKeepingPlace(Guid roomId, Guid anchor)
    {
        if (activeRoom.ActiveRoomId == roomId && cache.FindRoom(roomId) is { } room)
        {
            keepPlace(anchor, () => rebuild(room));
        }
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
        showStaleRows();
        TimelineEntryViewModel? anchor = previousFirstMessageId == Guid.Empty
            ? null
            : entries.FirstOrDefault(e => e is ITimelineMessageRow row && row.MessageId == previousFirstMessageId);
        if (anchor is not null)
        {
            scrollToEntry(anchor);
        }
    }

    /// <summary>Takes in a new message, or a new version of a held one.</summary>
    internal void AppendOrReplaceMessage(Guid roomId, ChatMessageItem message)
    {
        // Its row has left the held rows already: what is on screen follows.
        if (message.IsWithdrawn)
        {
            if (activeRoom.ActiveRoomId == roomId && cache.FindRoom(roomId) is { } shown)
            {
                rebuild(shown);
            }

            listInvalidated();
            return;
        }

        if (this.Overtaking(roomId, message) is { } newer)
        {
            // The held row stays; only the picture this device has just sent is added to it, so that it is not fetched.
            if (newer.Attachment is not { ImageBytes: null } held || message.Attachment is not { ImageBytes: { } bytes } sent)
            {
                return;
            }

            message = newer with { Attachment = held with { ImageBytes = bytes, ImageWidth = sent.ImageWidth, ImageHeight = sent.ImageHeight } };
        }

        Guid previousFirst = message.RoomSeq < 0 ? this.FirstCachedMessageId(roomId) : Guid.Empty;
        bool replacesCachedRow = message.RoomSeq < 0
            && cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? existing)
            && existing is not null
            && existing.Exists(m => m.MessageId == message.MessageId);
        bool isSeen = readMarker.IsSeen(roomId);
        (bool isNewMessage, string roomTitle, bool isSuppressed) = cache.AppendOrReplaceMessage(
            roomId,
            message,
            isSeen ? roomId : Guid.Empty,
            arrivals.IsAtBottom,
            loc);

        photoViewer.Refresh();
        forwarder.Refresh();
        listInvalidated();

        if (isNewMessage && message.IsDueReminder && !isSuppressed)
        {
            // Told to its own creator too, and without the sender: nobody wrote it.
            onDueReminderCandidate?.Invoke(roomId, roomTitle);
        }
        else if (isNewMessage && !message.IsMine && !isSuppressed)
        {
            onIncomingNotificationCandidate?.Invoke(this.Announce(roomId, roomTitle, message));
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
            else if (cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? rows) && rows!.Exists(m => m.MessageId == message.MessageId))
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

        if (isSeen && isNewMessage && !message.IsMine && !message.IsSystem && message.RoomSeq > 0)
        {
            readMarker.NoteSeen(roomId, message.RoomSeq);
        }
    }

    private ArrivedMessage Announce(Guid roomId, string roomTitle, ChatMessageItem message)
    {
        ConversationRoomItem? room = cache.FindRoom(roomId);
        return new ArrivedMessage(roomId, message.MessageId, message.RoomSeq, roomTitle, message.SenderName, room is { Kind: ConversationKind.Direct }, this.PreviewOf(room, message), message.FriendInvite is not null);
    }

    // A message that disappears leaves no copy with the operating system, which keeps what it was shown.
    private string PreviewOf(ConversationRoomItem? room, ChatMessageItem message)
    {
        if (room is null or { DisappearingSeconds: > 0 })
        {
            return string.Empty;
        }

        LastMessageAttachmentKind attachment = RoomPreviewText.AttachmentKindOf(message);
        string text = RoomPreviewText.Body(message.IsRecalled, message.Body, attachment, room.ExternalChannel, loc);
        return message.IsInternalNote ? loc.PreviewInternalNotePrefix + text : text;
    }

    // The row built from the reply of a send says "waiting" and has no change cursor. The server's change can arrive
    // before that reply: the row it gave says more, so the reply must not take its place.
    private ChatMessageItem? Overtaking(Guid roomId, ChatMessageItem message)
        => message is { IsAwaitingPlatform: true, ChangeSeq: 0 }
            && cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? rows)
                ? rows!.Find(row => row.ChangeSeq > 0 && row.ClientMessageId == message.ClientMessageId)
                : null;

    /// <summary>
    /// Shows the open room with its messages loaded again. The reader stays where they are; new messages below
    /// them are counted as pushed ones are.
    /// </summary>
    internal void ShowReloadedMessages(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> loaded,
        bool fromLocalStore,
        bool loadFailed,
        IReadOnlyList<ChatMessageItem>? changes)
    {
        // Before the merge, which would drop an ended row without telling anyone.
        dropEnded();

        // A reader at the end needs only the page; one reading further up keeps what is above it.
        int arrived = cache.ApplyReloadedMessages(room.RoomId, held, loaded, fromLocalStore || !arrivals.IsAtBottom, fromLocalStore, loadFailed, changes);
        if (!loadFailed && !fromLocalStore)
        {
            photoViewer.PageLoaded(room.RoomId, loaded);
        }

        // A change of an old message is not always among the rows shown.
        if (changes is not null)
        {
            removeRecalled(room.RoomId, changes);
        }

        // Rows above the reader can go: what they are reading stays where it is.
        keepPlace(Guid.Empty, () => rebuild(room));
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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>When, and up to where, a room is marked read.</summary>
/// <remarks>
/// A position the member has seen is owed to the server until it answers for it. A room gets one request at once and
/// then at most one per <see cref="s_interval"/>, with the newest owed position; only leaving the view does not wait.
/// Nothing is retried by time alone.
/// </remarks>
internal sealed class RoomReadMarker : IDisposable
{
    // Above the 5 seconds in which the server drops a second "seen" of a customer conversation.
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(6);

    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly IUIDispatcher _dispatcher;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _activeRoom;
    private readonly NewMessageCounter _arrivals;
    private readonly Action _listInvalidated;
    private readonly TimeProvider _time;
    private readonly Dictionary<Guid, Mark> _marks = [];
    private bool _disposed;
    private Guid _seenRoomId;

    public RoomReadMarker(
        IWorkspaceSession session,
        RoomStateCache cache,
        IUIDispatcher dispatcher,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel activeRoom,
        NewMessageCounter arrivals,
        Action listInvalidated,
        TimeProvider time)
    {
        _session = session;
        _cache = cache;
        _dispatcher = dispatcher;
        _navigation = navigation;
        _activeRoom = activeRoom;
        _arrivals = arrivals;
        _listInvalidated = listInvalidated;
        _time = time;
        _navigation.PropertyChanged += (_, e) =>
        {
            // At once: a phone that goes to the background may suspend the timer.
            if (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsInView) && !_navigation.IsInView)
            {
                this.SendOwed(atOnce: true);
            }

            this.NoticeWhatIsSeen();
        };
        _activeRoom.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
            {
                this.NoticeWhatIsSeen();
            }
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        foreach (Mark mark in _marks.Values)
        {
            mark.StopWaiting();
        }

        _marks.Clear();
    }

    /// <summary>
    /// The one rule of what the member can see, and so of what counts as read: the app is in front, the room is open,
    /// its timeline is on screen (a phone showing the list or the details is not) and at its end.
    /// </summary>
    internal bool IsSeen(Guid roomId)
        => _navigation.IsInView
            && roomId == _activeRoom.ActiveRoomId
            && _arrivals.IsAtBottom
            && _navigation.ActiveSection is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel
            && (!_navigation.IsCompactLayout || (_navigation.IsMobileConversationOpen && !_navigation.IsMobileDetailsOpen));

    /// <summary>
    /// Marks <paramref name="room"/> read up to its last message if the member can see it and it has something unread,
    /// and sends what is still owed for it.
    /// </summary>
    internal Task MarkRoomReadIfNeededAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (_disposed || room.IsOverseeReadOnly || !this.IsSeen(room.RoomId))
        {
            return Task.CompletedTask;
        }

        // The row as it is now: the caller's may be older than an answer that came since.
        room = _cache.FindRoom(room.RoomId) ?? room;
        if (room.UnreadCount > 0 || room.MentionCount > 0)
        {
            this.MarkOf(room.RoomId).Owe(room.LastSeq);
        }

        return _marks.TryGetValue(room.RoomId, out Mark? mark) ? this.SendWhenDueAsync(room.RoomId, mark, ct) : Task.CompletedTask;
    }

    /// <summary>Marks the open room read if the member can see it and its messages are there.</summary>
    internal async Task MarkSeenRoomAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        // The open room first: it may have a newer position than the one it still owes.
        Task open = _cache.FindRoom(_activeRoom.ActiveRoomId) is { } room && _cache.HasLoadedMessages(room.RoomId)
            ? this.MarkRoomReadIfNeededAsync(room, ct)
            : Task.CompletedTask;
        this.SendOwed(atOnce: false);
        await open.ConfigureAwait(true);
    }

    /// <summary>A message of somebody else came into a room the member sees: its position is owed to the server.</summary>
    internal void NoteSeen(Guid roomId, long roomSeq)
    {
        if (_disposed || _cache.FindRoom(roomId) is not { IsOverseeReadOnly: false })
        {
            return;
        }

        Mark mark = this.MarkOf(roomId);
        if (roomSeq > mark.Answered)
        {
            mark.Owe(roomSeq);
            this.SendOwed(atOnce: false);
        }
    }

    /// <summary>
    /// A pushed customer conversation as the member has it: the session counts every message until a mark is answered,
    /// also one that arrived while it was watched, so the push does not raise the unread count of a watched row.
    /// </summary>
    internal ConversationRoomItem AsWatched(ConversationRoomItem pushed)
    {
        this.Answer(pushed.RoomId, pushed.LastReadSeq);
        if (_cache.FindRoom(pushed.RoomId) is not { } row || pushed.UnreadCount <= row.UnreadCount)
        {
            return pushed;
        }

        bool watched = (this.IsSeen(pushed.RoomId) && _cache.HasLoadedMessages(pushed.RoomId))
            || (_marks.TryGetValue(pushed.RoomId, out Mark? mark) && mark.Owed is not null);
        return watched ? pushed with { UnreadCount = row.UnreadCount } : pushed;
    }

    /// <summary>Every way of coming into view ends here: whatever changes what is seen, a room that turns seen is marked.</summary>
    internal void NoticeWhatIsSeen()
    {
        Guid seen = this.IsSeen(_activeRoom.ActiveRoomId) ? _activeRoom.ActiveRoomId : Guid.Empty;
        if (seen == _seenRoomId)
        {
            return;
        }

        _seenRoomId = seen;
        if (seen != Guid.Empty)
        {
            // Posted: a change of screen sets several properties, and only the outcome counts.
            _dispatcher.Post(() => _ = this.MarkSeenRoomAsync());
        }
    }

    /// <summary>Takes over how far the server says a room is read; the sidebar follows when that changes its row.</summary>
    internal void UpdateRoomReadStateLocal(Guid roomId, long lastReadSeq, int mentionCount)
    {
        this.Answer(roomId, lastReadSeq);
        if (_cache.UpdateRoomReadState(roomId, lastReadSeq, mentionCount))
        {
            _listInvalidated();
        }
    }

    private Mark MarkOf(Guid roomId)
    {
        if (!_marks.TryGetValue(roomId, out Mark? mark))
        {
            _marks[roomId] = mark = new Mark();
        }

        return mark;
    }

    // What is owed at or below a position the server has is owed no longer.
    private void Answer(Guid roomId, long upToSeq)
    {
        if (_marks.TryGetValue(roomId, out Mark? mark))
        {
            mark.Answered = Math.Max(mark.Answered, upToSeq);
            if (mark.Owed <= upToSeq)
            {
                mark.Owed = null;
            }
        }
    }

    private void SendOwed(bool atOnce)
    {
        foreach ((Guid roomId, Mark mark) in _marks.ToArray())
        {
            _ = atOnce ? this.SendAsync(roomId, mark, CancellationToken.None) : this.SendWhenDueAsync(roomId, mark, CancellationToken.None);
        }
    }

    private Task SendWhenDueAsync(Guid roomId, Mark mark, CancellationToken ct)
    {
        if (mark.Owed is null || mark.Owed <= mark.Sending || mark.Wait is not null)
        {
            return Task.CompletedTask;
        }

        TimeSpan left = mark.SentAt is { } sentAt ? s_interval - _time.GetElapsedTime(sentAt) : TimeSpan.Zero;
        if (left <= TimeSpan.Zero)
        {
            return this.SendAsync(roomId, mark, ct);
        }

        int wait = ++mark.Waits;
        mark.Wait = _time.CreateTimer(
            _ => _dispatcher.Post(() => this.OnWaitEnded(roomId, mark, wait)),
            null,
            left,
            Timeout.InfiniteTimeSpan);
        return Task.CompletedTask;
    }

    // A wait that was stopped after its timer fired has another number, or none is running.
    private void OnWaitEnded(Guid roomId, Mark mark, int wait)
    {
        if (!_disposed && mark.Wait is not null && mark.Waits == wait)
        {
            _ = this.SendAsync(roomId, mark, CancellationToken.None);
        }
    }

    private async Task SendAsync(Guid roomId, Mark mark, CancellationToken ct)
    {
        if (mark.Owed is not { } upToSeq || upToSeq <= mark.Sending)
        {
            return;
        }

        mark.StopWaiting();
        mark.Sending = upToSeq;
        mark.SentAt = _time.GetTimestamp();
        OpStatus status;
        try
        {
            status = await SaveCall
                .RunAsync(() => _session.MarkReadAsync(roomId, upToSeq, ct), OpStatus.Unavailable)
                .ConfigureAwait(true);
        }
        finally
        {
            if (mark.Sending == upToSeq)
            {
                mark.Sending = null;
            }
        }

        // Without the server's Ok the position stays owed and goes with the next thing that happens.
        if (status == OpStatus.Ok && !_disposed)
        {
            this.TakeAnswer(roomId, mark, upToSeq);
        }
    }

    private void TakeAnswer(Guid roomId, Mark mark, long upToSeq)
    {
        if (_cache.FindRoom(roomId) is not { } row || upToSeq >= row.LastSeq)
        {
            this.UpdateRoomReadStateLocal(roomId, upToSeq, 0);
            return;
        }

        // Something lies above what was sent: a mention there is still news, and so is what nobody saw.
        int unread = this.UnreadAbove(row, Math.Max(upToSeq, mark.Seen));
        this.UpdateRoomReadStateLocal(roomId, upToSeq, row.MentionCount);
        if (_cache.FindRoom(roomId) is { } marked && marked.UnreadCount != unread)
        {
            _cache.UpdateRoom(marked with { UnreadCount = unread });
            _listInvalidated();
        }
    }

    // Counted from the held messages only when they reach the head of the row; else the row's count stays.
    private int UnreadAbove(ConversationRoomItem row, long position)
        => _cache.TryGetRoomMessages(row.RoomId, out List<ChatMessageItem>? held) && held is not null && held.Exists(m => m.RoomSeq >= row.LastSeq)
            ? Math.Min(row.UnreadCount, held.Count(m => m.RoomSeq > position && m.RaisesUnread(row.Section)))
            : row.UnreadCount;

    /// <summary>What one room owes the server.</summary>
    private sealed class Mark
    {
        /// <summary>The newest position seen and not yet answered for.</summary>
        public long? Owed { get; set; }

        /// <summary>The newest position seen.</summary>
        public long Seen { get; private set; }

        /// <summary>How far the server has said the room is read.</summary>
        public long Answered { get; set; }

        /// <summary>The position of the request that is running.</summary>
        public long? Sending { get; set; }

        /// <summary>When the last request went.</summary>
        public long? SentAt { get; set; }

        /// <summary>Runs until the next request may go.</summary>
        public ITimer? Wait { get; set; }

        public int Waits { get; set; }

        public void Owe(long roomSeq)
        {
            this.Owed = Math.Max(this.Owed ?? roomSeq, roomSeq);
            this.Seen = Math.Max(this.Seen, roomSeq);
        }

        public void StopWaiting()
        {
            this.Wait?.Dispose();
            this.Wait = null;
        }
    }
}

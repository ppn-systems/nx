// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>When, and up to where, a room is marked read.</summary>
internal sealed class RoomReadMarker : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly IUIDispatcher _dispatcher;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _activeRoom;
    private readonly NewMessageCounter _arrivals;
    private readonly Action _listInvalidated;
    private bool _disposed;
    private Guid _seenRoomId;
    private (Guid RoomId, long UpToSeq) _marking;

    public RoomReadMarker(
        IWorkspaceSession session,
        RoomStateCache cache,
        IUIDispatcher dispatcher,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel activeRoom,
        NewMessageCounter arrivals,
        Action listInvalidated)
    {
        _session = session;
        _cache = cache;
        _dispatcher = dispatcher;
        _navigation = navigation;
        _activeRoom = activeRoom;
        _arrivals = arrivals;
        _listInvalidated = listInvalidated;
        _navigation.PropertyChanged += (_, _) => this.NoticeWhatIsSeen();
        _activeRoom.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
            {
                this.NoticeWhatIsSeen();
            }
        };
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;

    /// <summary>
    /// The one rule of what the member can see, and so of what counts as read: the app is in front, the room is open,
    /// its timeline is on screen (a phone showing the list or the details is not) and at its end.
    /// </summary>
    internal bool IsSeen(Guid roomId)
        => _navigation.IsAppInFront
            && roomId == _activeRoom.ActiveRoomId
            && _arrivals.IsAtBottom
            && _navigation.ActiveSection is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel
            && (!_navigation.IsCompactLayout || (_navigation.IsMobileConversationOpen && !_navigation.IsMobileDetailsOpen));

    /// <summary>Marks <paramref name="room"/> read up to its last message if the member can see it.</summary>
    internal async Task MarkRoomReadIfNeededAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (!this.IsSeen(room.RoomId) || (room.UnreadCount <= 0 && room.MentionCount <= 0))
        {
            return;
        }

        (Guid, long) mark = (room.RoomId, room.LastSeq);
        if (_marking == mark)
        {
            return;
        }

        _marking = mark;
        OpStatus status;
        try
        {
            status = await SaveCall
                .RunAsync(() => _session.MarkReadAsync(room.RoomId, room.LastSeq, ct), OpStatus.Unavailable)
                .ConfigureAwait(true);
        }
        finally
        {
            _marking = default;
        }

        // Without the server's Ok the room stays unread; the next focus or sync asks again.
        if (status == OpStatus.Ok)
        {
            this.UpdateRoomReadStateLocal(room.RoomId, room.LastSeq, 0);
        }
    }

    /// <summary>Marks the open room read if the member can see it and its messages are there.</summary>
    internal async Task MarkSeenRoomAsync(CancellationToken ct = default)
    {
        if (!_disposed && _cache.FindRoom(_activeRoom.ActiveRoomId) is { } room && _cache.HasLoadedMessages(room.RoomId))
        {
            await this.MarkRoomReadIfNeededAsync(room, ct).ConfigureAwait(true);
        }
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

    /// <summary>Takes over how far a room is read; the sidebar follows when that changes its row.</summary>
    internal void UpdateRoomReadStateLocal(Guid roomId, long lastReadSeq, int mentionCount)
    {
        if (_cache.UpdateRoomReadState(roomId, lastReadSeq, mentionCount))
        {
            _listInvalidated();
        }
    }
}

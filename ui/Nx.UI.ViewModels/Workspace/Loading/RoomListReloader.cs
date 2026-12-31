// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Loading;

/// <summary>Loads the room list, from the local store and from the server, and applies it to the cache.</summary>
internal sealed class RoomListReloader : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly RoomListLoads _listLoads = new();

    public bool IsDisposed { get; private set; }

    public RoomListReloader(IWorkspaceSession session, RoomStateCache cache, ActiveRoomViewModel room, MessageTimelineViewModel timeline)
    {
        _session = session;
        _cache = cache;
        _room = room;
        _timeline = timeline;
    }

    /// <summary>Raised after the server's list replaced the one on screen.</summary>
    public event Action? Reloaded;

    /// <inheritdoc cref="RoomListLoads.Abandon" />
    public void Abandon() => _listLoads.Abandon();

    public void Dispose()
    {
        this.IsDisposed = true;
        _listLoads.Dispose();
    }

    /// <summary>Applies the rooms of the local store; true when it has any.</summary>
    public async Task<bool> ApplyStoredAsync(CancellationToken ct)
    {
        bool hasRooms = false;
        await _listLoads.RunAsync(
                async token =>
                {
                    using RoomReload reload = _cache.BeginReload();
                    IReadOnlyList<ConversationRoomItem> cachedRooms = await _session.LoadCachedRoomsAsync(token).ConfigureAwait(true);
                    if (cachedRooms.Count > 0 && !this.IsDisposed)
                    {
                        hasRooms = true;
                        _cache.ReplaceMetadata(this.WithOverseenRoom(_cache.Reconcile(cachedRooms, reload)), _cache.QuickReplies);
                    }
                },
                asksServer: false,
                ct)
            .ConfigureAwait(true);
        return hasRooms;
    }

    // One load of the list at a time, from the request until its rooms are applied.
    public async Task<(bool Applied, ConversationRoomItem? OpenBefore)> ReloadAsync(CancellationToken ct)
    {
        bool applied = false;
        ConversationRoomItem? openBefore = null;
        await _listLoads.RunAsync(
                async token =>
                {
                    using RoomReload reload = _cache.BeginReload();
                    IReadOnlyList<ConversationRoomItem> rooms = await _session.LoadRoomsAsync(token).ConfigureAwait(true);
                    token.ThrowIfCancellationRequested();
                    if (this.IsDisposed)
                    {
                        return;
                    }

                    openBefore = _cache.FindRoom(_room.ActiveRoomId);
                    _cache.ReplaceMetadata(this.WithOverseenRoom(_cache.Reconcile(rooms, reload)), _cache.QuickReplies);
                    applied = true;
                    this.Reloaded?.Invoke();
                },
                asksServer: true,
                ct)
            .ConfigureAwait(true);
        return (applied, openBefore);
    }

    // An overseen room is never in the member's own list, so no list can say it is gone. The viewer can still show one.
    private IReadOnlyList<ConversationRoomItem> WithOverseenRoom(IReadOnlyList<ConversationRoomItem> rooms)
    {
        // A list asked for before the right was lost can answer after it.
        if (_session is ICustomerAccessWorkspaceSession { IsCustomerAccessWithheld: true })
        {
            rooms = [.. rooms.Where(static r => r.Section != WorkspaceSection.Omnichannel)];
        }

        Guid viewed = _timeline.PhotoViewer.IsOpen ? _timeline.PhotoViewerRoomId : Guid.Empty;
        foreach (Guid roomId in (ReadOnlySpan<Guid>)[_room.ActiveRoomId, viewed])
        {
            if (_cache.FindRoom(roomId) is { IsOverseeReadOnly: true } open && !rooms.Any(r => r.RoomId == open.RoomId))
            {
                rooms = [open, .. rooms];
            }
        }

        return rooms;
    }
}

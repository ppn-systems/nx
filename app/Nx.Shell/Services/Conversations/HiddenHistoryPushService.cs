// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Conversations;

/// <summary>
/// Handles the push that says another device of the member hid or cleared messages: a burst of them becomes one
/// pass that removes the rows of each room held here, then reads the room list for the previews and badges.
/// </summary>
internal sealed class HiddenHistoryPushService(
    IRoomSocketClient socket,
    RoomSyncSessionService roomSync,
    ILocalWorkspaceStore store,
    LocalizationService loc,
    TimeProvider time,
    Func<Guid> currentMemberId) : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _pending = [];
    private bool _running;
    private bool _disposed;

    /// <summary>Raised with the current list row of a room whose history changed.</summary>
    public event Action<RoomHistoryRemoval>? RoomChanged;

    /// <summary>Raised each time the loop goes idle; lets tests wait on a signal instead of a clock.</summary>
    public event Action? Idle;

    /// <summary>Takes one room-list push; every other kind is left alone.</summary>
    public void OnPush(ChatRoomListPush push)
    {
        ArgumentNullException.ThrowIfNull(push);
        if (push.ChangeKind != RoomListChangeKind.HistoryHidden)
        {
            return;
        }

        CancellationToken ct;
        lock (_gate)
        {
            _ = _pending.Add(push.RoomId);
            if (_running || _disposed)
            {
                return;
            }

            _running = true;
            ct = _cts.Token;
        }

        _ = this.RunAsync(ct);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (true)
        {
            lock (_gate)
            {
                if (_pending.Count == 0 || _disposed)
                {
                    _running = false;
                    break;
                }
            }

            try
            {
                await Task.Delay(RoomListPushService.CoalesceDelay, time, ct).ConfigureAwait(false);
                Guid[] rooms;
                lock (_gate)
                {
                    rooms = [.. _pending];
                    _pending.Clear();
                }

                await this.ApplyAsync(rooms, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }

        this.Idle?.Invoke();
    }

    private async Task ApplyAsync(Guid[] roomIds, CancellationToken ct)
    {
        for (int i = 0; i < roomIds.Length; i++)
        {
            try
            {
                _ = await roomSync.SyncRemovalsAsync(roomIds[i], ct).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Best effort: the next load of the room removes the same rows.
            catch (Exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                // The other rooms of the pass, and the room list, are still read.
            }
        }

        SyncRoomsOutcome outcome;
        try
        {
            outcome = await socket.SyncRoomsAsync(ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Best effort: the next room-list load brings the same previews and badges.
        catch (Exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return;
        }

        if (!outcome.IsOk)
        {
            return;
        }

        DateTimeOffset now = time.GetUtcNow();
        for (int i = 0; i < outcome.Rooms.Count; i++)
        {
            if (Array.IndexOf(roomIds, outcome.Rooms[i].RoomId) >= 0)
            {
                ConversationRoomItem room = WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], currentMemberId(), loc, now);
                try
                {
                    await store.UpsertRoomAsync(room, ct).ConfigureAwait(false);
                    roomSync.KeepRoomRow(room.RoomId, null);
                }
#pragma warning disable CA1031 // The store is a cache (a full disk, for one): the screen and later pushes go on.
                catch (Exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    roomSync.KeepRoomRow(room.RoomId, room);
                }

                this.RoomChanged?.Invoke(new RoomHistoryRemoval(room.RoomId, 0, [], room));
            }
        }
    }
}

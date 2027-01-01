// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.SessionEvents;

/// <summary>
/// Reads the members of the open room again after they were said to have changed. It waits first, so that a burst of
/// changes makes one read, leaves a gap between two reads of a room, and reads once more when a change arrives during a
/// read, so the last change is never lost. Called on the UI thread only.
/// </summary>
internal sealed class RoomMembersRefresh : IDisposable
{
    /// <summary>Quiet window after the first change before the members are read.</summary>
    internal static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(300);

    /// <summary>The longest random wait added to <see cref="Delay"/>.</summary>
    internal static readonly TimeSpan Spread = TimeSpan.FromMilliseconds(700);

    /// <summary>The shortest time from the end of one read of a room to the start of the next.</summary>
    internal static readonly TimeSpan Gap = TimeSpan.FromSeconds(5);

    private readonly ActiveRoomViewModel _room;
    private readonly Func<Guid, Task> _reload;
    private readonly CancellationTokenSource _cts = new();
    private Guid _pending;
    private Guid _readRoom;
    private long _readAt;
    private bool _running;

    public RoomMembersRefresh(ActiveRoomViewModel room, Func<Guid, Task> reload)
    {
        _room = room;
        _reload = reload;
    }

    /// <summary>A room that is not open is left alone: opening it reads its members.</summary>
    public void Request(Guid roomId)
    {
        if (roomId == Guid.Empty || roomId != _room.ActiveRoomId)
        {
            return;
        }

        _pending = roomId;
        if (!_running)
        {
            _ = this.RunAsync(_cts.Token);
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private TimeSpan Wait(Guid roomId)
    {
        TimeSpan wait = Delay + (Spread * _room.ReloadJitter());
        if (roomId != _readRoom)
        {
            return wait;
        }

        TimeSpan rest = Gap - _room.Time.GetElapsedTime(_readAt);
        return rest > wait ? rest : wait;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        _running = true;
        try
        {
            while (_pending != Guid.Empty)
            {
                await Task.Delay(this.Wait(_pending), _room.Time, ct).ConfigureAwait(true);
                Guid roomId = _pending;
                _pending = Guid.Empty;
                if (roomId == _room.ActiveRoomId)
                {
                    // A list that cannot be read again stays as it is; the next change or opening reads it.
                    _ = await SessionCallGuard
                        .RunAsync(
                            async () =>
                            {
                                await _reload(roomId).ConfigureAwait(true);
                                return true;
                            },
                            false)
                        .ConfigureAwait(true);
                    _readRoom = roomId;
                    _readAt = _room.Time.GetTimestamp();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The workspace is closing.
        }
        finally
        {
            _running = false;
        }
    }
}

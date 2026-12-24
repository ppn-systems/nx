// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.SessionEvents;

/// <summary>
/// Reads the members of the open room again after the server said that they changed. It waits first, so that a burst of
/// changes makes one read, and reads once more when a change arrives during a read. Called on the UI thread only.
/// </summary>
internal sealed class RoomMembersRefresh : IDisposable
{
    /// <summary>Quiet window after the first change before the members are read.</summary>
    internal static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(300);

    private readonly ActiveRoomViewModel _room;
    private readonly Func<Guid, Task> _reload;
    private readonly CancellationTokenSource _cts = new();
    private Guid _pending;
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

    private async Task RunAsync(CancellationToken ct)
    {
        _running = true;
        try
        {
            while (_pending != Guid.Empty)
            {
                await Task.Delay(Delay, _room.Time, ct).ConfigureAwait(true);
                Guid roomId = _pending;
                _pending = Guid.Empty;
                if (roomId == _room.ActiveRoomId)
                {
                    // A list that cannot be read again stays as it is; the next change or opening reads it.
                    _ = await SaveCall
                        .RunAsync(
                            async () =>
                            {
                                await _reload(roomId).ConfigureAwait(true);
                                return true;
                            },
                            false)
                        .ConfigureAwait(true);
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

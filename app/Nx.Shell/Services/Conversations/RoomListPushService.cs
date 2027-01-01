// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Conversations;

/// <summary>
/// Handles room-list pushes: read state goes straight to the callback, a removal is raised at once, and a burst of
/// joins and metadata hints becomes one coalesced room sync whose result is raised so the room list converges.
/// </summary>
internal sealed class RoomListPushService : IDisposable
{
    /// <summary>Quiet window after the first metadata hint before the room sync runs.</summary>
    public static readonly TimeSpan CoalesceDelay = TimeSpan.FromMilliseconds(300);

    private readonly IRoomSocketClient _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<Guid> _currentMemberId;
    private readonly Action<Guid, long, int> _onReadState;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();

    // Rooms removed since the running sync was sent: its reply may predate the removal.
    private readonly HashSet<Guid> _removed = [];

    // Rooms this device is leaving or deleting itself.
    private readonly HashSet<Guid> _leaving = [];
    private bool _dirty;
    private bool _running;
    private bool _disposed;

    /// <summary>Creates the service over the chat socket.</summary>
    public RoomListPushService(IRoomSocketClient socket, LocalizationService loc, TimeProvider time, Func<Guid> currentMemberId, Action<Guid, long, int> onReadState)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(currentMemberId);
        ArgumentNullException.ThrowIfNull(onReadState);
        _socket = socket;
        _loc = loc;
        _time = time;
        _currentMemberId = currentMemberId;
        _onReadState = onReadState;
    }

    /// <summary>
    /// Raised when a room is left or deleted; the flag is true when this device asked for it. Raised inside the
    /// same lock as <see cref="PreferencesChanged"/>, so a subscriber never sees an older list after a removal.
    /// </summary>
    public event Action<Guid, bool>? RoomRemoved;

    /// <summary>Raised once per completed sync with the freshly mapped internal rooms.</summary>
    public event Action<IReadOnlyList<ConversationRoomItem>>? PreferencesChanged;

    /// <summary>Raised each time the refresh loop goes idle (nothing pending); lets tests wait on a signal instead of a clock.</summary>
    public event Action? Idle;

    /// <summary>
    /// Starts a leave or delete of this device, so that the push it causes is marked as its own. Returns the task
    /// of <paramref name="removal"/> itself.
    /// </summary>
    public Task<OpStatus> RunOwnRemovalAsync(Guid roomId, Func<Task<OpStatus>> removal)
    {
        ArgumentNullException.ThrowIfNull(removal);
        lock (_gate)
        {
            _ = _leaving.Add(roomId);
        }

        Task<OpStatus> task = removal();
        _ = this.UnmarkUnlessRemovedAsync(roomId, task);
        return task;
    }

    private async Task UnmarkUnlessRemovedAsync(Guid roomId, Task<OpStatus> removal)
    {
        try
        {
            if (await removal.ConfigureAwait(false) == OpStatus.Ok)
            {
                return;
            }
        }
#pragma warning disable CA1031 // The caller of the removal gets the failure; here it only means nothing was removed.
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        lock (_gate)
        {
            _ = _leaving.Remove(roomId);
        }
    }

    /// <summary>Handles one room-list push.</summary>
    public void OnPush(ChatRoomListPush push)
    {
        ArgumentNullException.ThrowIfNull(push);
        if (push.ChangeKind == RoomListChangeKind.ReadStateUpdated)
        {
            _onReadState(push.RoomId, push.LastReadSeq, push.MentionCount);
            return;
        }

        if (push.ChangeKind is RoomListChangeKind.Left or RoomListChangeKind.RoomDeleted)
        {
            lock (_gate)
            {
                if (!_disposed)
                {
                    _ = _removed.Add(push.RoomId);
                    this.RoomRemoved?.Invoke(push.RoomId, _leaving.Remove(push.RoomId));
                }
            }

            return;
        }

        if (push.ChangeKind is not (RoomListChangeKind.Joined or RoomListChangeKind.MetadataUpdated))
        {
            return;
        }

        CancellationToken ct;
        lock (_gate)
        {
            if (push.ChangeKind == RoomListChangeKind.Joined)
            {
                _ = _removed.Remove(push.RoomId);
                _ = _leaving.Remove(push.RoomId);
            }

            _dirty = true;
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
        bool released = false;
        try
        {
            while (true)
            {
                try
                {
                    await Task.Delay(CoalesceDelay, _time, ct).ConfigureAwait(false);
                    lock (_gate)
                    {
                        _dirty = false;
                        _removed.Clear();
                    }

                    SyncRoomsOutcome outcome = await _socket.SyncRoomsAsync(ct).ConfigureAwait(false);
                    if (outcome.IsOk && !ct.IsCancellationRequested)
                    {
                        DateTimeOffset now = _time.GetUtcNow();
                        List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
                        for (int i = 0; i < outcome.Rooms.Count; i++)
                        {
                            rooms.Add(WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], _currentMemberId(), _loc, now));
                        }

                        lock (_gate)
                        {
                            if (!_disposed)
                            {
                                _ = rooms.RemoveAll(room => _removed.Contains(room.RoomId));
                                this.PreferencesChanged?.Invoke(rooms);
                            }
                        }
                    }
                }
#pragma warning disable CA1031 // Best effort: any failure, including a cancellation that is not ours, must not stop the loop.
                catch (Exception)
#pragma warning restore CA1031
                {
                    // The next push or the next full room load repairs the state.
                }

                lock (_gate)
                {
                    if (!_dirty || ct.IsCancellationRequested)
                    {
                        _running = false;
                        released = true;
                        break;
                    }
                }
            }
        }
        finally
        {
            if (!released)
            {
                lock (_gate)
                {
                    _running = false;
                }
            }
        }

        this.Idle?.Invoke();
    }
}

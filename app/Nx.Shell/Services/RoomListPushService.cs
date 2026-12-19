// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>
/// Handles room-list pushes: read state goes straight to the callback, and a burst of metadata hints becomes one
/// coalesced room sync whose result is raised so other devices converge on the caller's room preferences.
/// A <see cref="RoomListChangeKind.Left"/> or <see cref="RoomListChangeKind.RoomDeleted"/> push purges that room's local cache.
/// </summary>
internal sealed class RoomListPushService : IDisposable
{
    /// <summary>Quiet window after the first metadata hint before the room sync runs.</summary>
    public static readonly TimeSpan CoalesceDelay = TimeSpan.FromMilliseconds(300);

    private readonly IChatSocketClient _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly ILocalWorkspaceStore _store;
    private readonly Action<Guid, long, int> _onReadState;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private bool _dirty;
    private bool _running;
    private bool _disposed;

    /// <summary>Creates the service over the chat socket.</summary>
    public RoomListPushService(IChatSocketClient socket, LocalizationService loc, TimeProvider time, ILocalWorkspaceStore store, Action<Guid, long, int> onReadState)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(onReadState);
        _socket = socket;
        _loc = loc;
        _time = time;
        _store = store;
        _onReadState = onReadState;
    }

    /// <summary>Raised once per completed sync with the freshly mapped internal rooms.</summary>
    public event Action<IReadOnlyList<ConversationRoomItem>>? PreferencesChanged;

    /// <summary>Raised each time the refresh loop goes idle (nothing pending); lets tests wait on a signal instead of a clock.</summary>
    public event Action? Idle;

    /// <summary>Handles one room-list push; Left and RoomDeleted purge the room's cache; every kind other than read state and metadata is otherwise ignored.</summary>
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
            _ = this.RemoveRoomCacheAsync(push.RoomId);
            return;
        }

        if (push.ChangeKind != RoomListChangeKind.MetadataUpdated)
        {
            return;
        }

        CancellationToken ct;
        lock (_gate)
        {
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

    private async Task RemoveRoomCacheAsync(Guid roomId)
    {
        CancellationToken ct;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            ct = _cts.Token;
        }

        try
        {
            await _store.RemoveRoomAsync(roomId, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Best effort: a failed purge must never surface from a push handler.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Best effort: the next full room sync (`ReplaceRoomsAsync`) removes any room the server no longer lists.
        }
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
                    }

                    SyncRoomsOutcome outcome = await _socket.SyncRoomsAsync(ct).ConfigureAwait(false);
                    if (outcome.IsOk && !ct.IsCancellationRequested)
                    {
                        DateTimeOffset now = _time.GetUtcNow();
                        List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
                        for (int i = 0; i < outcome.Rooms.Count; i++)
                        {
                            rooms.Add(WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], _loc, now));
                        }

                        this.PreferencesChanged?.Invoke(rooms);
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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>
/// Handles room-list pushes: read state goes straight to the callback, and a burst of metadata hints becomes one
/// coalesced room sync whose result is raised so other devices converge on the caller's room preferences.
/// </summary>
internal sealed class RoomListPushService : IDisposable
{
    /// <summary>Quiet window after the first metadata hint before the room sync runs.</summary>
    public static readonly TimeSpan CoalesceDelay = TimeSpan.FromMilliseconds(300);

    private readonly IChatSocketClient _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Action<Guid, long, int> _onReadState;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private bool _dirty;
    private bool _running;

    /// <summary>Creates the service over the chat socket.</summary>
    public RoomListPushService(IChatSocketClient socket, LocalizationService loc, TimeProvider time, Action<Guid, long, int> onReadState)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(onReadState);
        _socket = socket;
        _loc = loc;
        _time = time;
        _onReadState = onReadState;
    }

    /// <summary>Raised once per completed sync with the freshly mapped internal rooms.</summary>
    public event Action<IReadOnlyList<ConversationRoomItem>>? PreferencesChanged;

    /// <summary>Handles one room-list push; every kind other than read state and metadata is ignored.</summary>
    public void OnPush(ChatRoomListPush push)
    {
        ArgumentNullException.ThrowIfNull(push);
        if (push.ChangeKind == RoomListChangeKind.ReadStateUpdated)
        {
            _onReadState(push.RoomId, push.LastReadSeq, push.MentionCount);
            return;
        }

        if (push.ChangeKind != RoomListChangeKind.MetadataUpdated)
        {
            return;
        }

        lock (_gate)
        {
            _dirty = true;
            if (_running || _cts.IsCancellationRequested)
            {
                return;
            }

            _running = true;
        }

        _ = this.RunAsync(_cts.Token);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        bool again = true;
        while (again)
        {
            try
            {
                await Task.Delay(CoalesceDelay, _time, ct).ConfigureAwait(false);
                lock (_gate)
                {
                    _dirty = false;
                }

                SyncRoomsOutcome outcome = await _socket.SyncRoomsAsync(ct).ConfigureAwait(false);
                if (outcome.IsOk)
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
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                lock (_gate)
                {
                    _running = false;
                }

                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best effort: the next push or the next full room load repairs the state.
            }

            lock (_gate)
            {
                again = _dirty;
                _running = again;
            }
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Brings a message into view: selects its room when it is not the active one, highlights it when the timeline already
/// holds it, otherwise asks the host to load the history window around its room sequence and tries again.
/// </summary>
public sealed class MessageJumpCoordinator
{
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, Task> _selectRoom;
    private readonly Func<Guid, bool> _tryHighlight;
    private readonly Func<Guid, long, Task<bool>> _loadWindow;

    /// <summary>Creates the coordinator over host-supplied delegates.</summary>
    /// <param name="room">Active-room context used to decide whether a room switch is needed.</param>
    /// <param name="selectRoom">Makes a room the active one and loads its timeline.</param>
    /// <param name="tryHighlight">Highlights and scrolls to a message already present in the active timeline; false when absent.</param>
    /// <param name="loadWindow">Loads the messages around a room sequence into the active timeline; false when nothing was loaded.</param>
    public MessageJumpCoordinator(
        IActiveRoomContext room,
        Func<Guid, Task> selectRoom,
        Func<Guid, bool> tryHighlight,
        Func<Guid, long, Task<bool>> loadWindow)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(selectRoom);
        ArgumentNullException.ThrowIfNull(tryHighlight);
        ArgumentNullException.ThrowIfNull(loadWindow);
        _room = room;
        _selectRoom = selectRoom;
        _tryHighlight = tryHighlight;
        _loadWindow = loadWindow;
    }

    /// <summary>Makes a jump the newest one; the result answers whether it still is.</summary>
    internal Func<Func<bool>>? BeginJump { get; init; }

    /// <summary>Watches from now on; the result answers whether no newer jump started and the room was not left.</summary>
    internal Func<Func<bool>>? WatchJump { get; init; }

    /// <summary>Called by a jump that showed its target; one that was overtaken never calls it.</summary>
    internal Action? Shown { get; init; }

    /// <summary>
    /// Jumps to a message. Returns <see langword="true"/> when it was highlighted, <see langword="false"/> when it no longer
    /// exists (cleared, expired or recalled since it was found) and nothing else was changed. A jump that a newer one or
    /// leaving the room overtook returns <see langword="true"/>: there is nothing to say about it.
    /// </summary>
    public async Task<bool> JumpAsync(Guid roomId, Guid messageId, long roomSeq)
    {
        if (messageId == Guid.Empty)
        {
            return false;
        }

        Func<bool>? newest = this.BeginJump?.Invoke();
        if (roomId != Guid.Empty && roomId != _room.ActiveRoomId)
        {
            await _selectRoom(roomId).ConfigureAwait(true);
        }

        if (newest?.Invoke() == false)
        {
            return true;
        }

        if (_tryHighlight(messageId))
        {
            this.Shown?.Invoke();
            return true;
        }

        Guid targetRoom = roomId == Guid.Empty ? _room.ActiveRoomId : roomId;
        if (roomSeq <= 0 || targetRoom != _room.ActiveRoomId)
        {
            return false;
        }

        Func<bool>? stays = this.WatchJump?.Invoke();
        bool loaded = await _loadWindow(targetRoom, roomSeq).ConfigureAwait(true);
        if (stays?.Invoke() == false)
        {
            return true;
        }

        if (!loaded || !_tryHighlight(messageId))
        {
            return false;
        }

        this.Shown?.Invoke();
        return true;
    }
}

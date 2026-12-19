// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace;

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
    private readonly Func<Guid, string?> _roomTitle;

    /// <summary>Creates the coordinator over host-supplied delegates.</summary>
    /// <param name="room">Active-room context used to decide whether a room switch is needed.</param>
    /// <param name="selectRoom">Makes a room the active one and loads its timeline.</param>
    /// <param name="tryHighlight">Highlights and scrolls to a message already present in the active timeline; false when absent.</param>
    /// <param name="loadWindow">Loads the messages around a room sequence into the active timeline; false when nothing was loaded.</param>
    /// <param name="roomTitle">Resolves a room title for display, or null when the room is unknown.</param>
    public MessageJumpCoordinator(
        IActiveRoomContext room,
        Func<Guid, Task> selectRoom,
        Func<Guid, bool> tryHighlight,
        Func<Guid, long, Task<bool>> loadWindow,
        Func<Guid, string?> roomTitle)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(selectRoom);
        ArgumentNullException.ThrowIfNull(tryHighlight);
        ArgumentNullException.ThrowIfNull(loadWindow);
        ArgumentNullException.ThrowIfNull(roomTitle);
        _room = room;
        _selectRoom = selectRoom;
        _tryHighlight = tryHighlight;
        _loadWindow = loadWindow;
        _roomTitle = roomTitle;
    }

    /// <summary>Resolves a room title for display, or null when the room is unknown.</summary>
    public string? RoomTitle(Guid roomId) => _roomTitle(roomId);

    /// <summary>
    /// Jumps to a message. Returns <see langword="true"/> when it was highlighted, <see langword="false"/> when it no longer
    /// exists (cleared, expired or recalled since it was found) and nothing else was changed.
    /// </summary>
    public async Task<bool> JumpAsync(Guid roomId, Guid messageId, long roomSeq)
    {
        if (messageId == Guid.Empty)
        {
            return false;
        }

        if (roomId != Guid.Empty && roomId != _room.ActiveRoomId)
        {
            await _selectRoom(roomId).ConfigureAwait(true);
        }

        if (_tryHighlight(messageId))
        {
            return true;
        }

        Guid targetRoom = roomId == Guid.Empty ? _room.ActiveRoomId : roomId;
        return roomSeq > 0
            && targetRoom == _room.ActiveRoomId
            && await _loadWindow(targetRoom, roomSeq).ConfigureAwait(true)
            && _tryHighlight(messageId);
    }
}

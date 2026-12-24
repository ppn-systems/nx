// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;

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
    private readonly Func<Guid, long, Task<OpStatus>> _loadWindow;

    /// <summary>Creates the coordinator over host-supplied delegates.</summary>
    /// <param name="room">Active-room context used to decide whether a room switch is needed.</param>
    /// <param name="selectRoom">Makes a room the active one and loads its timeline.</param>
    /// <param name="tryHighlight">Highlights and scrolls to a message already present in the active timeline; false when absent.</param>
    /// <param name="loadWindow">Loads the messages around a room sequence into the active timeline; returns the server's status.</param>
    public MessageJumpCoordinator(
        IActiveRoomContext room,
        Func<Guid, Task> selectRoom,
        Func<Guid, bool> tryHighlight,
        Func<Guid, long, Task<OpStatus>> loadWindow)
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

    // What to say after a jump to a search hit: empty when it was shown, or when a newer jump or leaving the room
    // overtook it, also one that then failed. "No longer available" only when the server answered without it.
    internal async Task<string> JumpAsync(Guid roomId, Guid messageId, long roomSeq, LocalizationService loc)
    {
        Func<bool>? newest = this.BeginJump?.Invoke();
        Func<bool>? stays = null;
        bool Overtaken() => newest?.Invoke() == false || stays?.Invoke() == false;

        ActionNotice attempt = new(loc);
        bool gone = false;
        _ = await attempt
            .RunAsync(
                async () =>
                {
                    try
                    {
                        if (roomId != Guid.Empty && roomId != _room.ActiveRoomId)
                        {
                            await _selectRoom(roomId).ConfigureAwait(true);
                        }

                        if (Overtaken())
                        {
                            return OpStatus.Ok;
                        }

                        if (_tryHighlight(messageId))
                        {
                            this.Shown?.Invoke();
                            return OpStatus.Ok;
                        }

                        Guid targetRoom = roomId == Guid.Empty ? _room.ActiveRoomId : roomId;
                        if (roomSeq <= 0 || targetRoom != _room.ActiveRoomId)
                        {
                            return OpStatus.Fault;
                        }

                        stays = this.WatchJump?.Invoke();
                        OpStatus status = await _loadWindow(targetRoom, roomSeq).ConfigureAwait(true);
                        if (Overtaken())
                        {
                            return OpStatus.Ok;
                        }

                        if (status == OpStatus.Ok && _tryHighlight(messageId))
                        {
                            this.Shown?.Invoke();
                            return OpStatus.Ok;
                        }

                        gone = status is OpStatus.Ok or OpStatus.NotFound;
                        return gone ? OpStatus.NotFound : status;
                    }
                    catch (Exception ex) when (SaveCall.IsFailure(ex) && Overtaken())
                    {
                        SaveCall.Record(ex);
                        return OpStatus.Ok;
                    }
                },
                _ => gone ? loc.SearchMessageUnavailable : null)
            .ConfigureAwait(true);
        return attempt.Text;
    }
}

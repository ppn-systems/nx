// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.ViewModels.Workspace.Pictures.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Pictures;

/// <summary>
/// The one limit on the picture bytes that rows hold, over every attached account. Rooms that are not open lose theirs
/// first, the least recently shown before the others; then the open rooms lose what is not on screen. What goes is read
/// from the media cache of the device when it is wanted again.
/// </summary>
/// <param name="limitBytes">Encoded bytes that may be held.</param>
public sealed class PictureBudget(long limitBytes = 32L * 1024 * 1024)
{
    private readonly List<IPictureRows> _holders = [];

    // Least recently shown first; a room that was never shown is not in it.
    private readonly List<(IPictureRows Holder, Guid RoomId)> _shown = [];

    private bool _hidden;
    private bool _wasInFront;

    // A start in the tray: no window yet, so nothing is on screen and nothing is kept.
    internal bool NeverShown => _hidden && !_wasInFront;

    private bool _locked;

    /// <summary>
    /// Empties the decoded pictures that views keep, when an account is closed or the app locks or unlocks. The
    /// argument is true while the app is locked: nothing more is to be kept then.
    /// </summary>
    public Action<bool>? ForgetDecoded { get; set; }

    internal void SetLocked(bool locked)
    {
        _locked = locked;
        this.ForgetDecoded?.Invoke(locked);
    }

    internal void Attach(IPictureRows holder) => _holders.Add(holder);

    internal void Detach(IPictureRows holder)
    {
        _ = _holders.Remove(holder);
        _ = _shown.RemoveAll(room => ReferenceEquals(room.Holder, holder));
        this.ForgetDecoded?.Invoke(_locked);
    }

    internal void Shown(IPictureRows holder, Guid roomId)
    {
        _ = _shown.Remove((holder, roomId));
        _shown.Add((holder, roomId));
    }

    /// <summary>Lets pictures go until the limit holds, or nothing is left that is off screen.</summary>
    internal void Trim()
    {
        List<(IPictureRows Holder, PictureRoom Room)> rooms = this.Rooms();
        long over = rooms.Sum(static r => r.Room.Bytes) - (this.NeverShown ? 0 : limitBytes);
        if (over <= 0)
        {
            return;
        }

        foreach ((IPictureRows holder, PictureRoom room) in rooms
            .OrderBy(static r => r.Room.IsOpen)
            .ThenBy(r => _shown.IndexOf((r.Holder, r.Room.RoomId))))
        {
            over -= holder.Drop(room.RoomId, over);
            if (over <= 0)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Out of the front, every picture that is not on screen goes. The first time in front after a start in the tray,
    /// the details panels get theirs.
    /// </summary>
    internal void SetInFront(bool isInFront)
    {
        if (!isInFront)
        {
            _hidden = true;
            foreach ((IPictureRows holder, PictureRoom room) in this.Rooms())
            {
                _ = holder.Drop(room.RoomId, long.MaxValue);
            }

            return;
        }

        bool first = this.NeverShown;
        _wasInFront = true;
        if (first)
        {
            foreach (IPictureRows holder in _holders)
            {
                holder.BringBackPanel();
            }
        }
    }

    private List<(IPictureRows Holder, PictureRoom Room)> Rooms()
        => [.. _holders.SelectMany(static holder => holder.Rooms().Select(room => (holder, room)))];
}

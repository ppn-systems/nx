// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.ViewModels.Workspace.Pictures.Abstractions;

/// <summary>A room whose rows hold picture bytes.</summary>
internal readonly record struct PictureRoom(Guid RoomId, bool IsOpen, long Bytes);

/// <summary>Rows that hold picture bytes under a <see cref="PictureBudget"/>.</summary>
internal interface IPictureRows
{
    /// <summary>The rooms that hold bytes which could be read again.</summary>
    IEnumerable<PictureRoom> Rooms();

    /// <summary>Lets go the oldest pictures of a room that are off screen, up to <paramref name="atLeast"/> bytes.</summary>
    /// <returns>The bytes let go.</returns>
    long Drop(Guid roomId, long atLeast);

    /// <summary>Reads again what the details panel shows and was let go.</summary>
    void BringBackPanel();
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Abstractions;

/// <summary>
/// Read-only, pull-only view of the room the workspace currently shows. Read members at use time on the UI
/// thread only; a returned snapshot may be stale after the next <c>await</c>.
/// </summary>
public interface IActiveRoomContext
{
    /// <summary>Identifier of the active room; <see cref="Guid.Empty"/> while no room is selected.</summary>
    Guid ActiveRoomId { get; }

    /// <summary>Snapshot of the active room as the host holds it right now; null when none is selected or it is not cached.</summary>
    ConversationRoomItem? ActiveRoom { get; }

    /// <summary>The host's active-room omnichannel flag; it is not recomputed from the room section.</summary>
    bool IsOmnichannelRoom { get; }
}

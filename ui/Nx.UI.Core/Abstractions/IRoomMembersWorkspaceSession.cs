// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Abstractions;

/// <summary>Optional capability: the server says when somebody else changed who is in a room, or a role in it.</summary>
public interface IRoomMembersWorkspaceSession
{
    /// <summary>Raised, on any thread, with the id of the room whose members are worth reading again.</summary>
    event Action<Guid>? RoomMembersChanged;
}

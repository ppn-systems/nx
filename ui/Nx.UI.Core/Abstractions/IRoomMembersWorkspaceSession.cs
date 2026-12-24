// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>Optional capability: the server says when somebody else changed who is in a room, or a role in it.</summary>
public interface IRoomMembersWorkspaceSession
{
    /// <summary>Raised, on any thread, with the id of the room whose members are worth reading again.</summary>
    event Action<Guid>? RoomMembersChanged;

    /// <summary>
    /// Reads the members of a room and says whether the server answered this read. When it did not, the members are
    /// the stored copy, which may be older than what is on screen.
    /// </summary>
    Task<(bool Answered, IReadOnlyList<ConversationMemberItem> Members)> ReloadMembersAsync(Guid roomId, CancellationToken ct = default);
}

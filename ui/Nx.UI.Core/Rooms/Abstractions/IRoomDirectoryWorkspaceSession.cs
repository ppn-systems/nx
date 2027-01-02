// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Rooms.Abstractions;

/// <summary>New internal rooms: a group, a public group to join, a direct chat to open.</summary>
public interface IRoomDirectoryWorkspaceSession
{
    /// <summary>Creates a new internal chat group or channel.</summary>
    Task<ConversationRoomItem?> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default);

    /// <summary>
    /// Returns one page of the public groups whose name holds <paramref name="query"/>, ignoring accents; an empty cursor
    /// asks for the first page. A refusal is its status, and a call that got no answer throws.
    /// </summary>
    Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default);

    /// <summary>Joins a public group. A refusal is its status, and a call that got no answer throws.</summary>
    Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Opens or lazily creates a 1-1 direct conversation with <paramref name="peerMemberId"/>.</summary>
    Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Rooms;

namespace Nx.Socket.Chat.Contacts;

/// <summary>
/// Outcome of <see cref="Chat.Abstractions.IContactSocketClient.SyncContactsAsync"/>.
/// </summary>
public sealed record SyncContactsOutcome(
    OpStatus Status,
    bool AllowStrangerMessages,
    IReadOnlyList<FriendContactSnapshot> Friends,
    IReadOnlyList<FriendRequestSnapshot> IncomingRequests,
    IReadOnlyList<FriendRequestSnapshot> OutgoingRequests,
    IReadOnlyList<RoomInvitationSnapshot> RoomInvitations)
{
    /// <summary>True when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

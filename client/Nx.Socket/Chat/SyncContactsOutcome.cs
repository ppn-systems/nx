// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Outcome of <see cref="Abstractions.IContactSocketClient.SyncContactsAsync"/>.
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

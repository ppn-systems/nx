// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Rooms;

namespace Nx.Socket.Chat.Administration;

/// <summary>One page of the members of one administered channel.</summary>
public sealed record AdministeredRoomMembersOutcome(
    OpStatus Status,
    IReadOnlyList<RoomMemberSnapshot> Members,
    bool HasMore);

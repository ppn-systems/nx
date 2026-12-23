// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>One page of the members of one administered channel.</summary>
public sealed record AdministeredRoomMembersOutcome(
    OpStatus Status,
    Guid RoomId,
    IReadOnlyList<RoomMemberSnapshot> Members,
    bool HasMore);

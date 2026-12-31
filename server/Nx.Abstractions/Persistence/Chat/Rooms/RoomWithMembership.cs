// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Rooms;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>
/// Room plus the caller's membership, read together; <see cref="Membership"/> is null for a non-member.
/// </summary>
public sealed record RoomWithMembership(RoomRecord Room, RoomMemberRecord? Membership);

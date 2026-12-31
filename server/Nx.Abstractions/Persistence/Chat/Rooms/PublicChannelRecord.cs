// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>One public channel as a member who may join it sees it.</summary>
/// <param name="RoomId">Channel.</param>
/// <param name="Name">Channel name.</param>
/// <param name="Topic">Channel topic.</param>
/// <param name="MemberCount">Number of members.</param>
/// <param name="IsJoined">Whether the caller is a member.</param>
public sealed record PublicChannelRecord(RoomId RoomId, string Name, string Topic, int MemberCount, bool IsJoined);

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Rooms;

/// <summary>One public channel of a browse page.</summary>
public sealed record PublicChannelSnapshot(Guid RoomId, string Name, string Topic, int MemberCount, bool IsJoined);

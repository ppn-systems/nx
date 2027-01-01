// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Messages;

/// <summary>Immutable client-side snapshot of an ephemeral typing push.</summary>
public sealed record RoomTypingPush(Guid RoomId, Guid MemberId, bool IsTyping);

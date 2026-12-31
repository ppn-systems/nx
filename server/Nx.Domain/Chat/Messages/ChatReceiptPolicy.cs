// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Pure thresholds deciding when typing and read-receipt signals are fanned out (large rooms stay pull-only).
/// </summary>
public static class ChatReceiptPolicy
{
    /// <summary>Largest member count of a "small" room that gets per-member read positions and live receipts.</summary>
    public const int SmallRoomMaxMembers = 20;

    /// <summary>Largest member count of a room in which typing is fanned out.</summary>
    public const int TypingMaxRoomMembers = 50;

    /// <summary>Returns <see langword="true"/> when <paramref name="memberCount"/> is within <see cref="SmallRoomMaxMembers"/>.</summary>
    public static bool IsSmallRoom(int memberCount) => memberCount <= SmallRoomMaxMembers;

    /// <summary>Returns <see langword="true"/> when typing may be fanned out to a room of <paramref name="memberCount"/> members.</summary>
    public static bool CanFanOutTyping(int memberCount) => memberCount <= TypingMaxRoomMembers;
}

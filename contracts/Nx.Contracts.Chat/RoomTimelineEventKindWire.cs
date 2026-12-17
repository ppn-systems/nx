// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Chat;

/// <summary>
/// Wire representation of a room timeline push event kind.
/// </summary>
public enum RoomTimelineEventKindWire : byte
{
    /// <summary>A new message was committed to the room timeline.</summary>
    MessageCreated = 1,
}

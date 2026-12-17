// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Chat;

/// <summary>
/// Wire representation of a room's posting policy.
/// </summary>
public enum RoomPostPolicyWire : byte
{
    /// <summary>All room members can post messages.</summary>
    AllMembers = 0,

    /// <summary>Only moderators and owners can post messages (announcement mode).</summary>
    ModeratorsOnly = 1,
}

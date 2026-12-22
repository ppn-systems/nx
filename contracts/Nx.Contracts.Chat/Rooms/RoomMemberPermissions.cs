// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// Configurable capability flags granted to standard (non-moderator/non-owner) members of a group or channel.
/// </summary>
[Flags]
public enum RoomMemberPermissions
{
    /// <summary>No member-level management permissions.</summary>
    None = 0,

    /// <summary>Allows regular members to rename the group or change its avatar.</summary>
    ChangeNameAndAvatar = 1 << 0,

    /// <summary>Allows regular members to pin or unpin messages and board notes.</summary>
    PinMessagesAndNotes = 1 << 1,

    /// <summary>Allows regular members to create notes and reminders on the group board.</summary>
    CreateNotesAndReminders = 1 << 2,

    /// <summary>Allows regular members to send messages in the room.</summary>
    SendMessages = 1 << 3,

    /// <summary>All standard member capabilities enabled.</summary>
    All = ChangeNameAndAvatar | PinMessagesAndNotes | CreateNotesAndReminders | SendMessages,
}

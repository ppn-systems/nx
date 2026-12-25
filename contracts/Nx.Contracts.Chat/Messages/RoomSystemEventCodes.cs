// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Messages;

/// <summary>
/// The body of a <see cref="MessageKind.System"/> message in a room: a code each client turns into its own words,
/// so no sentence and no name is stored.
/// </summary>
public static class RoomSystemEventCodes
{
    /// <summary>An organization administrator appointed a room owner.</summary>
    public const string AdministratorAppointedOwner = "admin.owner_appointed";

    /// <summary>An organization administrator made a room owner a plain member.</summary>
    public const string AdministratorRemovedOwner = "admin.owner_removed";

    /// <summary>An organization administrator added members.</summary>
    public const string AdministratorAddedMembers = "admin.members_added";

    /// <summary>An organization administrator removed a member.</summary>
    public const string AdministratorRemovedMember = "admin.member_removed";

    /// <summary>An organization administrator closed the room.</summary>
    public const string AdministratorClosedRoom = "admin.room_closed";

    /// <summary>An organization administrator opened the room again.</summary>
    public const string AdministratorReopenedRoom = "admin.room_reopened";

    /// <summary>The time of a reminder on the room's board came; the sender is the member who made it.</summary>
    public const string ReminderDue = "reminder.due";

    /// <summary>The history up to here was cleared for every member; the sender is the member who did it.</summary>
    public const string HistoryCleared = "history.cleared";
}

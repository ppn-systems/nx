// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>Pure rules of a reminder that fires.</summary>
public static class ReminderPolicy
{
    /// <summary>A reminder found later than this is marked fired and nothing else happens: the push age limit.</summary>
    public static readonly TimeSpan MaxLateness = TimeSpan.FromHours(1);

    /// <summary>Returns true when <paramref name="dueAt"/> is too far behind <paramref name="now"/> to be told.</summary>
    public static bool IsTooLate(DateTimeOffset dueAt, DateTimeOffset now) => now - dueAt > MaxLateness;

    /// <summary>
    /// Who is alerted among the members of the room at the time it fires: everybody who neither muted the room nor set it
    /// to notify nothing, and the creator whatever they set. With <paramref name="creatorOnly"/> only the creator. A
    /// creator who is no longer a member is not in <paramref name="members"/> and gets nothing.
    /// </summary>
    public static List<MemberId> Recipients(
        IReadOnlyList<RoomMemberRecord> members,
        MemberId creatorId,
        bool creatorOnly,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(members);

        List<MemberId> recipients = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            RoomMemberRecord member = members[i];
            if (member.MemberId == creatorId
                || (!creatorOnly && member.NotifyLevel != NotifyLevel.None && !(member.MutedUntil > now)))
            {
                recipients.Add(member.MemberId);
            }
        }

        return recipients;
    }
}

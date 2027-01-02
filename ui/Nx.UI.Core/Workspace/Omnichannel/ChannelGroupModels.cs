// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Workspace.Omnichannel;

/// <summary>Role of a member inside an external channel group.</summary>
public enum ChannelGroupMemberRole : byte
{
    /// <summary>Regular group member.</summary>
    Member = 0,

    /// <summary>Deputy administrator.</summary>
    Deputy = 1,

    /// <summary>Group owner / creator.</summary>
    Owner = 2,
}

/// <summary>Active tab inside the channel group members sub-pane.</summary>
public enum ChannelGroupMemberTab : byte
{
    /// <summary>Current group members.</summary>
    Members = 0,

    /// <summary>Pending join requests.</summary>
    Pending = 1,

    /// <summary>Blocked users.</summary>
    Blocked = 2,
}

/// <summary>Active tab inside the channel group board sub-pane.</summary>
public enum ChannelGroupBoardTab : byte
{
    /// <summary>Group notes.</summary>
    Notes = 0,

    /// <summary>Group reminders.</summary>
    Reminders = 1,

    /// <summary>Pinned messages.</summary>
    Pins = 2,
}

/// <summary>Active mode inside the channel group hub dialog.</summary>
public enum ChannelGroupHubMode : byte
{
    /// <summary>Create a new channel group from friends.</summary>
    CreateGroup = 0,

    /// <summary>Preview and join a group by invite link.</summary>
    JoinLink = 1,

    /// <summary>View and act on pending group invitations.</summary>
    InviteBox = 2,

    /// <summary>Add friends into the active channel group.</summary>
    AddMembers = 3,
}

/// <summary>Nine-flag settings snapshot of an external channel group, matching the connector bitmask.</summary>
public sealed record ChannelGroupSettings(
    bool BlockName,
    bool SignAdminMsg,
    bool SetTopicOnly,
    bool EnableMsgHistory,
    bool JoinApproval,
    bool LockCreatePost,
    bool LockCreatePoll,
    bool LockSendMsg,
    bool LockViewMember)
{
    /// <summary>Default all-false settings.</summary>
    public static readonly ChannelGroupSettings Empty = new(false, false, false, false, false, false, false, false, false);

    /// <summary>Unpacks the 9-bit mask returned by <c>GetGroupInfo</c>.</summary>
    public static ChannelGroupSettings FromMask(long mask)
        => new(
            (mask & 1) != 0,
            (mask & 2) != 0,
            (mask & 4) != 0,
            (mask & 8) != 0,
            (mask & 16) != 0,
            (mask & 32) != 0,
            (mask & 64) != 0,
            (mask & 128) != 0,
            (mask & 256) != 0);

    /// <summary>Packs the 9 flags into the bitmask expected by <c>UpdateGroupSettings</c>.</summary>
    public long ToMask()
    {
        long mask = 0;
        if (this.BlockName)
        {
            mask |= 1;
        }

        if (this.SignAdminMsg)
        {
            mask |= 2;
        }

        if (this.SetTopicOnly)
        {
            mask |= 4;
        }

        if (this.EnableMsgHistory)
        {
            mask |= 8;
        }

        if (this.JoinApproval)
        {
            mask |= 16;
        }

        if (this.LockCreatePost)
        {
            mask |= 32;
        }

        if (this.LockCreatePoll)
        {
            mask |= 64;
        }

        if (this.LockSendMsg)
        {
            mask |= 128;
        }

        if (this.LockViewMember)
        {
            mask |= 256;
        }

        return mask;
    }
}

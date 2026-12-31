// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;

/// <summary>
/// What the member pressed on one card and what came of it, kept while its row is built again or another
/// conversation is shown.
/// </summary>
internal sealed class FriendInviteActState
{
    /// <summary>The answer on its way, or <see langword="null"/>.</summary>
    public ChannelFriendInviteAnswer? Sending { get; private set; }

    /// <summary>How the last press came out when the server did not take it, with what the card then said.</summary>
    public ChannelFriendInviteReply? Failure { get; private set; }

    private (ChannelFriendInviteState State, ChannelFriendInviteNote Note) _failedOn;

    /// <summary>False when an answer is already on its way: a press is sent once.</summary>
    public bool Start(ChannelFriendInviteAnswer answer)
    {
        if (this.Sending is not null)
        {
            return false;
        }

        this.Sending = answer;
        this.Failure = null;
        return true;
    }

    public void Finish(ChannelFriendInviteReply reply, ChannelFriendInviteItem held)
    {
        this.Sending = null;
        if (reply.Status == OpStatus.Ok)
        {
            return;
        }

        this.Failure = reply;
        ChannelFriendInviteItem shown = reply.Invite ?? held;
        _failedOn = (shown.State, shown.Note);
    }

    /// <summary>A card that changed since answers the failure.</summary>
    public ChannelFriendInviteReply? FailureOn(ChannelFriendInviteItem invite)
    {
        if (this.Failure is not null && _failedOn != (invite.State, invite.Note))
        {
            this.Failure = null;
        }

        return this.Failure;
    }
}

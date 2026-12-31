// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>The cards of received friend requests: their changes and the answers of this member.</summary>
public sealed partial class MessageTimelineViewModel
{
    // Kept across rooms: an answer on its way stays on its way.
    private readonly Dictionary<Guid, FriendInviteActState> _friendInviteActs = [];

    private void WatchFriendInvites()
    {
        if (_session is IChannelFriendInviteWorkspaceSession invites)
        {
            invites.ChannelFriendInviteChanged += this.OnFriendInviteChanged;
            // The account list says whether answering is on.
            _session.ChannelAccountNoticesChanged += this.OnAccountsListed;
        }
    }

    private void UnwatchFriendInvites()
    {
        if (_session is IChannelFriendInviteWorkspaceSession invites)
        {
            invites.ChannelFriendInviteChanged -= this.OnFriendInviteChanged;
            _session.ChannelAccountNoticesChanged -= this.OnAccountsListed;
        }
    }

    private void OnAccountsListed(IReadOnlyList<ChannelAccountNoticeItem> notices)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.RefreshShownFriendInvites();
            }
        });

    // A changed card is no new message: nothing turns unread and nothing notifies.
    private void OnFriendInviteChanged(Guid roomId, Guid messageId, ChannelFriendInviteItem invite)
        => _dispatcher.Post(() =>
        {
            if (!_disposed && _cache.UpdateMessageFriendInvite(roomId, messageId, invite))
            {
                this.ScheduleRebuild(roomId, keepPlace: true);
            }
        });

    /// <summary>Builds the rows again when a card is shown: who may answer it changed.</summary>
    internal void RefreshShownFriendInvites()
    {
        if (this.TimelineEntries.OfType<FriendInviteEntryViewModel>().Any() && _cache.FindRoom(_room.ActiveRoomId) is { } open)
        {
            this.ScheduleRebuild(open.RoomId, keepPlace: true);
        }
    }

    private FriendInviteActState? FindFriendInviteAct(Guid messageId) => _friendInviteActs.GetValueOrDefault(messageId);

    private void AnswerFriendInvite(FriendInviteEntryViewModel row, ChannelFriendInviteAnswer answer)
        => _ = this.AnswerFriendInviteAsync(row.RoomId, row.MessageId, row.Invite, answer);

    // Sent once. Nothing sends it again: the card says what came of it and the agent decides.
    private async Task AnswerFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem held, ChannelFriendInviteAnswer answer)
    {
        if (_session is not IChannelFriendInviteWorkspaceSession invites)
        {
            return;
        }

        if (!_friendInviteActs.TryGetValue(messageId, out FriendInviteActState? state))
        {
            state = new FriendInviteActState();
            _friendInviteActs.Add(messageId, state);
        }

        if (!state.Start(answer))
        {
            return;
        }

        this.ScheduleRebuild(roomId, keepPlace: true);
        ChannelFriendInviteReply reply = new(OpStatus.Fault, ChannelFriendRequestRefusal.None, null);
        try
        {
            reply = await invites.AnswerChannelFriendInviteAsync(roomId, messageId, answer).ConfigureAwait(true);
        }
        finally
        {
            state.Finish(reply, held);
            if (!_disposed)
            {
                if (reply.Invite is { } now)
                {
                    _ = _cache.UpdateMessageFriendInvite(roomId, messageId, now);
                }

                this.ScheduleRebuild(roomId, keepPlace: true);
            }
        }
    }
}

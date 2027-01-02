// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;

/// <summary>Builds what the row of a received friend request shows.</summary>
internal static class FriendInviteProjector
{
    public static FriendInviteEntryViewModel Row(
        ConversationRoomItem room,
        ChatMessageItem msg,
        ChannelFriendInviteItem invite,
        byte[]? picture,
        TimelineProjectionContext context,
        TimelineEntryViewModel? previous)
    {
        FriendInviteCard card = Card(room, msg, invite, picture, context);
        FriendInviteEntryViewModel row = previous is FriendInviteEntryViewModel held
            ? held
            : new FriendInviteEntryViewModel(msg.MessageId, room.RoomId, card, invite, context.AnswerFriendInvite);
        row.Invite = invite;
        row.Card = card;
        row.IsHighlighted = msg.MessageId == context.HighlightedMessageId;
        return row;
    }

    /// <summary>Whether the member may answer this conversation, as the server decides it.</summary>
    private static bool HasRight(ConversationRoomItem room, TimelineProjectionContext context)
        => context.RecallAuthority.CanHandle
            && (context.RecallAuthority.CanAssign
                || room.AssigneeMemberIds.Count == 0
                || room.AssigneeMemberIds.Contains(context.MemberId));

    private static FriendInviteCard Card(
        ConversationRoomItem room,
        ChatMessageItem msg,
        ChannelFriendInviteItem invite,
        byte[]? picture,
        TimelineProjectionContext context)
    {
        FriendInviteLabels labels = context.Labels.FriendInvite;
        string platform = context.Loc.Get(ChannelPresentationTable.For(room.ExternalChannel).NameKey);
        string greeting = msg.Body.Length == 0 || MessageBodyDisplay.IsPlaceholder(msg.Body, room.ExternalChannel) ? string.Empty : msg.Body;
        FriendInviteActState? act = context.FriendInviteAct(msg.MessageId);
        ChannelFriendInviteAnswer? sending = act?.Sending;
        ChannelFriendInviteReply? failure = act?.FailureOn(invite);

        bool hasRight = !msg.IsKept && !MessageActionPolicy.IsReadOnly(room) && HasRight(room, context);
        bool platformAnswers = room.ExternalChannel is { } kind && ChannelCapabilitiesTable.For(kind).ReceivedFriendRequests;
        bool open = invite.State is ChannelFriendInviteState.Waiting or ChannelFriendInviteState.Accepting or ChannelFriendInviteState.Declining;
        string reason = !open ? string.Empty
            : !hasRight ? labels.NoRight
            : !platformAnswers || context.CanAnswerFriendInvites == false ? labels.AnsweringOff
            : room.IsExternalSendUnavailable ? string.Format(context.Loc.ActiveCulture, labels.AccountNotReadyFormat, platform)
            : string.Empty;

        bool showsButtons = open && reason.Length == 0;
        // Closing calls no platform, so neither the switch nor the account stands in its way.
        bool showsClose = invite.State == ChannelFriendInviteState.Waiting && invite.Note != ChannelFriendInviteNote.None && hasRight;
        bool canPress = context.IsOnline && sending is null && invite.State == ChannelFriendInviteState.Waiting;

        // No answer to the packet says nothing about the platform: it reads as the unknown outcome.
        bool unanswered = failure is { Status: OpStatus.Fault };
        string state = sending switch
        {
            ChannelFriendInviteAnswer.Accept => labels.Accepting,
            ChannelFriendInviteAnswer.Decline => labels.Declining,
            ChannelFriendInviteAnswer.Close or null => StateText(context, invite, unanswered, platform),
            _ => StateText(context, invite, unanswered, platform),
        };

        string refusal = failure is null || unanswered ? string.Empty : RefusalText(context, failure, platform);
        return new FriendInviteCard(
            greeting.Length == 0 ? labels.Line : string.Format(context.Loc.ActiveCulture, labels.LineFormat, greeting),
            labels.Title,
            room.Title,
            VietnameseTextFolder.ExtractInitials(room.Title),
            room.AvatarColorIndex,
            picture,
            state,
            refusal.Length > 0 && refusal != reason ? refusal : reason,
            showsButtons,
            showsClose,
            canPress,
            labels.Accept,
            labels.Decline,
            labels.Close,
            string.Format(context.Loc.ActiveCulture, labels.AcceptNameFormat, room.Title),
            string.Format(context.Loc.ActiveCulture, labels.DeclineNameFormat, room.Title));
    }

    private static string StateText(TimelineProjectionContext context, ChannelFriendInviteItem invite, bool unanswered, string platform)
    {
        FriendInviteLabels labels = context.Labels.FriendInvite;
        if (invite.State == ChannelFriendInviteState.Waiting)
        {
            if (invite.Note == ChannelFriendInviteNote.Refused)
            {
                return string.Format(context.Loc.ActiveCulture, labels.RefusedFormat, platform);
            }

            return unanswered || invite.Note == ChannelFriendInviteNote.OutcomeUnknown
                ? string.Format(context.Loc.ActiveCulture, labels.UnknownFormat, platform)
                : labels.Waiting;
        }

        if (invite.State == ChannelFriendInviteState.Accepting)
        {
            return labels.Accepting;
        }

        if (invite.State == ChannelFriendInviteState.Declining)
        {
            return labels.Declining;
        }

        if (invite.State == ChannelFriendInviteState.Accepted)
        {
            return labels.Accepted;
        }

        return invite.State == ChannelFriendInviteState.Declined ? labels.Declined : labels.NoLongerOpen;
    }

    // About answering: the words of a refused send of a request would be wrong here.
    private static string RefusalText(TimelineProjectionContext context, ChannelFriendInviteReply reply, string platform)
    {
        FriendInviteLabels labels = context.Labels.FriendInvite;
        ChannelFriendRequestRefusal refusal = reply.Refusal;
        if (refusal is ChannelFriendRequestRefusal.KillSwitchOff or ChannelFriendRequestRefusal.CapabilityUnsupported)
        {
            return labels.AnsweringOff;
        }

        if (refusal == ChannelFriendRequestRefusal.AccountNotActive)
        {
            return string.Format(context.Loc.ActiveCulture, labels.AccountNotReadyFormat, platform);
        }

        if (refusal == ChannelFriendRequestRefusal.AccountPaused)
        {
            return string.Format(context.Loc.ActiveCulture, labels.AccountPausedFormat, platform);
        }

        if (refusal == ChannelFriendRequestRefusal.AnswerTooSoon)
        {
            return labels.AnswerTooSoon;
        }

        if (refusal == ChannelFriendRequestRefusal.AnswerWaiting)
        {
            return labels.AnswerWaiting;
        }

        if (refusal == ChannelFriendRequestRefusal.AnswerAttemptsUsed)
        {
            return labels.AttemptsUsed;
        }

        if (refusal == ChannelFriendRequestRefusal.DailyCapReached)
        {
            return labels.DailyCap;
        }

        if (reply.Status == OpStatus.Forbidden)
        {
            return labels.NoRight;
        }

        if (reply.Status == OpStatus.Unavailable)
        {
            return labels.AnsweringOff;
        }

        if (reply.Status == OpStatus.Conflict)
        {
            return labels.Changed;
        }

        if (reply.Status == OpStatus.NotFound)
        {
            return labels.Gone;
        }

        return reply.Status == OpStatus.RateLimited ? labels.TooFast : labels.Failed;
    }
}

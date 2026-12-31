// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>What a click on a row's avatar opens.</summary>
public enum SenderTarget
{
    /// <summary>The profile of the member who sent the message.</summary>
    Member,

    /// <summary>The details of the customer of the conversation.</summary>
    CustomerDetails,

    /// <summary>Nothing: a sender in a provider's group is no member and no customer of ours.</summary>
    None,
}

/// <summary>
/// Sender header and avatar column of a row, decided by its grouping. <see cref="IsOwnSide"/> says that the row stands
/// on the right; <see cref="AvatarBytes"/> is the sender's picture once it has arrived.
/// </summary>
public sealed record MessageHeader(
    string AvatarInitials,
    bool ShowSenderHeader,
    bool ShowAvatar,
    bool ShowAvatarSpacer,
    bool ShowAdminKeyBadge,
    byte[]? AvatarBytes = null,
    bool IsOwnSide = false,
    SenderTarget Target = SenderTarget.Member);

/// <summary>Quote-reply card of a row.</summary>
public sealed record MessageQuote(Guid TargetMessageId, string Author, string Snippet, bool CanJump);

/// <summary>Delivery tick of an outgoing row and the pill under the latest one.</summary>
public sealed record MessageDelivery(DeliveryTickKind Tick, string TickAccessibleName, bool HasBottomPill, string BottomPillText, string FailureText = "");

/// <summary>Displayed text of a row and its local markers.</summary>
public sealed record MessageContent(string ShownBody, bool IsPlaceholder, IReadOnlyList<MessageTextSpan> BodySpans, bool IsStarred, bool ShowTimestamp);

/// <summary>What the room and the signed-in member allow on a row.</summary>
public sealed record MessageRowRights(
    Guid RoomId,
    bool CanEdit,
    bool CanRecall,
    bool HasReactionPicker,
    bool IsReactionPickerEnabled,
    bool IsSharingBlocked,
    bool IsReadOnly,
    ReactionPalette? Palette,
    bool CanReply,
    bool CanVote = false,
    bool CanListVoters = false,
    bool CanClosePoll = false,
    bool IsPollClosed = false,
    bool CanReadChannelPoll = false,
    string PlatformName = "",
    bool CanVoteChannelPoll = false,
    bool CanEndChannelPoll = false,
    string ChannelPollVoterName = "",
    string ChannelPollCreatorName = "");

/// <summary>Everything that decides what a message row shows; a row is reused while its model is the same.</summary>
public sealed record MessageRowModel(
    ChatMessageItem Message,
    MessageHeader Header,
    MessageQuote? Quote,
    MessageDelivery Delivery,
    MessageContent Content,
    MessageRowRights Rights,
    TimelineLabels Labels)
{
    /// <summary>True when a row built from <paramref name="other"/> would look and act the same as one built from this model.</summary>
    public bool IsSameRow(MessageRowModel other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return ReferenceEquals(this.Labels, other.Labels)
            && this.Header == other.Header
            && this.Quote == other.Quote
            && this.Delivery == other.Delivery
            && this.Rights == other.Rights
            && this.Content with { BodySpans = other.Content.BodySpans } == other.Content
            && this.Content.BodySpans.SequenceEqual(other.Content.BodySpans)
            && IsSameMessage(this.Message, other.Message);
    }

    // Record equality compares lists by reference; a re-read message with equal lists is the same message.
    private static bool IsSameMessage(ChatMessageItem a, ChatMessageItem b)
        => ReferenceEquals(a, b)
            || (a with { Reactions = b.Reactions, MentionedMemberIds = b.MentionedMemberIds } == b
                && a.MentionedMemberIds.SequenceEqual(b.MentionedMemberIds)
                && a.Reactions.Count == b.Reactions.Count
                && a.Reactions.Zip(b.Reactions).All(static pair =>
                    pair.First with { ReactorIds = pair.Second.ReactorIds } == pair.Second
                    && pair.First.ReactorIds.SequenceEqual(pair.Second.ReactorIds)));
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Core.Messages;

/// <summary>
/// Immutable client representation of a chat message or internal agent note.
/// </summary>
public sealed record ChatMessageItem
{
    /// <summary>Server message identifier (or temporary ID while sending).</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Owning room identifier.</summary>
    public required Guid RoomId { get; init; }

    /// <summary>Per-room monotonic sequence number.</summary>
    public required long RoomSeq { get; init; }

    /// <summary>Client idempotency key.</summary>
    public Guid ClientMessageId { get; init; }

    /// <summary>Sender member identifier.</summary>
    public required Guid SenderId { get; init; }

    /// <summary>Resolved sender display name.</summary>
    public required string SenderName { get; init; }

    /// <summary>The sender's personal data was erased: no name is shown for them, whatever the client knew before.</summary>
    public bool IsSenderErased { get; init; }

    /// <summary>Avatar palette index (<c>0..5</c>).</summary>
    public int SenderColorIndex { get; init; }

    /// <summary>Whether the message was sent by the current signed-in member.</summary>
    public bool IsMine { get; init; }

    /// <summary>Whether this is a server-generated system timeline event.</summary>
    public bool IsSystem { get; init; }

    /// <summary>Whether this system event says that the time of a reminder on the room's board came: the one that notifies.</summary>
    public bool IsDueReminder { get; init; }

    /// <summary>The system line of a history cleared for everybody: its text names who did it.</summary>
    public bool IsHistoryCleared { get; init; }

    /// <summary>Whether this is an outbound message an agent sent through Nx; false for customer messages, internal notes and messages typed in the provider app.</summary>
    public bool IsAgentSent { get; init; }

    /// <summary>Whether this is an omnichannel internal note visible only to teammates.</summary>
    public bool IsInternalNote { get; init; }

    /// <summary>
    /// Whether the customer of an omnichannel conversation wrote the message. False for every reply, also one typed in
    /// the provider app, for internal notes and for internal chat.
    /// </summary>
    public bool IsFromCustomer { get; init; }

    /// <summary>Whether this send was refused because the platform's reply window is closed, so nothing was stored.</summary>
    public bool IsRefusedAsLate { get; init; }

    /// <summary>Whether this send was refused for a reason that can pass, so sending it again can succeed.</summary>
    public bool IsRefusalTransient { get; init; }

    /// <summary>
    /// Whether this row is a message that only this device holds, because it got no answer or a refusal that can pass.
    /// Such a row can be sent again or removed.
    /// </summary>
    public bool IsKept { get; init; }

    /// <summary>
    /// Says that a send stored nothing and put its text back into the composer: the row has left the held rows. No
    /// row that is shown carries it.
    /// </summary>
    public bool IsWithdrawn { get; init; }

    /// <summary>Message body text (empty when recalled).</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Optional inline quote-reply preview.</summary>
    public QuoteReplyPreview? QuoteReply { get; init; }

    /// <summary>
    /// Whether the message quotes one the current user wrote. Only the push that announces a new message says so.
    /// </summary>
    public bool RepliesToMe { get; init; }

    /// <summary>Optional image or file attachment preview.</summary>
    public ChatAttachmentPreview? Attachment { get; init; }

    /// <summary>
    /// What an administrator removed from the message. The row then carries no <see cref="Attachment"/>, and no body
    /// that was only generated from the file name.
    /// </summary>
    public RemovedFileKind RemovedFile { get; init; }

    /// <summary>
    /// The stored object of the removed file, or <see cref="Guid.Empty"/>. It only says which copy on the device to drop.
    /// </summary>
    public Guid RemovedFileObjectId { get; init; }

    /// <summary>Whether the current user is mentioned directly or via <c>@all</c>.</summary>
    public bool MentionsMe { get; init; }

    /// <summary>Structured member ids mentioned by the message (empty for omnichannel and recalled messages).</summary>
    public IReadOnlyList<Guid> MentionedMemberIds { get; init; } = [];

    /// <summary>Whether the message carries a structured <c>@all</c> mention.</summary>
    public bool MentionAll { get; init; }

    /// <summary>Whether the current user is mentioned by id (not only through <c>@all</c>).</summary>
    public bool MentionsMeDirectly { get; init; }

    /// <summary>Whether the message has been edited.</summary>
    public bool IsEdited { get; init; }

    /// <summary>Whether the message has been recalled/unsent.</summary>
    public bool IsRecalled { get; init; }

    /// <summary>Delivery status for outgoing messages.</summary>
    public MessageDeliveryState DeliveryState { get; init; } = MessageDeliveryState.Sent;

    /// <summary>
    /// Whether the server holds this outbound customer message and the platform has not taken it yet. It changes only the
    /// mark and its text: <see cref="DeliveryState"/> stays <see cref="MessageDeliveryState.Sent"/>, so every rule about a
    /// sent message holds for it.
    /// </summary>
    public bool IsAwaitingPlatform { get; init; }

    /// <summary>Why a failed or partially sent customer message was not sent; <see cref="MessageFailureReason.None"/> otherwise.</summary>
    public MessageFailureReason FailureReason { get; init; }

    /// <summary>The poll this message asks, or <see langword="null"/>.</summary>
    public PollItem? Poll { get; init; }

    /// <summary>The poll of a platform's group this message asks, or <see langword="null"/>.</summary>
    public ChannelPollItem? ChannelPoll { get; init; }

    /// <summary>The card of the friend request this message is, or <see langword="null"/>. Its greeting is the body.</summary>
    public ChannelFriendInviteItem? FriendInvite { get; init; }

    /// <summary>Aggregated reactions on this message.</summary>
    public IReadOnlyList<ReactionSummaryItem> Reactions { get; init; } = [];

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>When a disappearing message ends, as the server said; <see langword="null"/> when never or not told.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    /// <summary>Per-room sequence of the latest change to this message; guards against stale edit/recall snapshots (<c>0</c> when unknown).</summary>
    public long ModSeq { get; init; }

    /// <summary>
    /// Change cursor of a channel message (<c>0</c> when unknown and for internal chat). Kept apart from <see cref="ModSeq"/>:
    /// it counts across the organization's conversations and says nothing about the message's place in one of them.
    /// </summary>
    public long ChangeSeq { get; init; }

    /// <summary>Whether this message is pinned in the room.</summary>
    public bool IsPinned { get; init; }

    /// <summary>
    /// This snapshot as it replaces <paramref name="held"/>: a poll held stays unless this one says newer, a closed friend
    /// request stays closed, and a recalled message has none of them.
    /// </summary>
    public ChatMessageItem KeepingPoll(ChatMessageItem? held)
    {
        if (this.IsRecalled)
        {
            return this;
        }

        PollItem? poll = PollItem.Merge(held?.Poll, this.Poll);
        ChannelPollItem? channelPoll = ChannelPollItem.Merge(held?.ChannelPoll, this.ChannelPoll);
        ChannelFriendInviteItem? invite = ChannelFriendInviteItem.Merge(held?.FriendInvite, this.FriendInvite);
        return ReferenceEquals(poll, this.Poll) && ReferenceEquals(channelPoll, this.ChannelPoll) && ReferenceEquals(invite, this.FriendInvite)
            ? this
            : this with { Poll = poll, ChannelPoll = channelPoll, FriendInvite = invite };
    }

    /// <summary>
    /// Whether the message can raise the unread count of a room in <paramref name="section"/>: in a customer
    /// conversation only the customer's, in an internal room everybody's but the member's own.
    /// </summary>
    public bool RaisesUnread(WorkspaceSection section)
        => !this.IsSystem && (section == WorkspaceSection.Omnichannel ? this.IsFromCustomer : !this.IsMine);

    /// <summary>
    /// Whether the row stands on the member's side of a room in <paramref name="section"/>: in a customer conversation
    /// everything the organization sent, in an internal room the member's own. An internal note has its own form. It
    /// gives no rights: those follow <see cref="IsMine"/>.
    /// </summary>
    public bool IsOnOwnSide(WorkspaceSection section)
        => !this.IsInternalNote && (section == WorkspaceSection.Omnichannel ? !this.IsFromCustomer : this.IsMine);
}

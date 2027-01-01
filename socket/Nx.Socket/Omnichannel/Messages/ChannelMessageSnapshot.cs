// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Contacts;

namespace Nx.Socket.Omnichannel.Messages;

/// <summary>
/// Immutable client-side snapshot of an omnichannel message or internal note.
/// </summary>
/// <param name="MessageId">Wire field of the same name.</param>
/// <param name="ConversationId">Wire field of the same name.</param>
/// <param name="Seq">Wire field of the same name.</param>
/// <param name="Direction">Wire field of the same name.</param>
/// <param name="SenderMemberId">Wire field of the same name.</param>
/// <param name="ClientMessageId">Wire field of the same name.</param>
/// <param name="Body">Wire field of the same name.</param>
/// <param name="AttachmentObjectId">Wire field of the same name.</param>
/// <param name="AttachmentFileName">Wire field of the same name.</param>
/// <param name="AttachmentContentType">Wire field of the same name.</param>
/// <param name="AttachmentSizeBytes">Wire field of the same name.</param>
/// <param name="DeliveryState">Wire field of the same name.</param>
/// <param name="CreatedAtUnixMs">Wire field of the same name.</param>
/// <param name="QuotedMessageId">Wire field of the same name.</param>
/// <param name="IsRecalled">Wire field of the same name.</param>
/// <param name="CustomerReaction">Wire field of the same name.</param>
/// <param name="AgentReaction">Wire field of the same name.</param>
/// <param name="SenderProviderUserId">Provider-side sender id for an inbound group message; empty otherwise.</param>
/// <param name="SenderDisplayName">Provider-side sender display name for an inbound group message; empty when unknown.</param>
/// <param name="ModSeq">Wire field of the same name.</param>
/// <param name="FailureReason">Wire field of the same name.</param>
/// <param name="Poll">The provider poll the message is, or <see langword="null"/>.</param>
/// <param name="FriendInvite">The friend request card the message is, or <see langword="null"/>.</param>
/// <param name="RemovedFile">What an administrator removed from the message.</param>
public sealed record ChannelMessageSnapshot(
    Guid MessageId,
    Guid ConversationId,
    long Seq,
    MessageDirection Direction,
    Guid SenderMemberId,
    Guid ClientMessageId,
    string Body,
    Guid AttachmentObjectId,
    string AttachmentFileName,
    string AttachmentContentType,
    long AttachmentSizeBytes,
    DeliveryState DeliveryState,
    long CreatedAtUnixMs,
    Guid QuotedMessageId,
    bool IsRecalled,
    Reaction CustomerReaction,
    Reaction AgentReaction,
    string SenderProviderUserId = "",
    string SenderDisplayName = "",
    long ModSeq = 0,
    DeliveryFailureReason FailureReason = DeliveryFailureReason.None,
    ChannelPollSnapshot? Poll = null,
    ChannelFriendInviteSnapshot? FriendInvite = null,
    RemovedFileKind RemovedFile = RemovedFileKind.None);
